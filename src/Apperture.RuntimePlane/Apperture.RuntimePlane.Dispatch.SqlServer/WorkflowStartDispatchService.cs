using System.Text.Json;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Workflow;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Persistence.SqlServer;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel.Inputs;
using Microsoft.EntityFrameworkCore;

namespace Apperture.RuntimePlane.Dispatch.SqlServer;

/// <summary>
/// SQL workflow start dispatch: persists a durable handoff (start request + run + instance) and returns a run id.
/// Does not execute workflow steps (ADR-0001). Definition resolution is lifecycle-governed (Epic 27 — Epic27-Execution-Surface-Inventory.md).
/// </summary>
public sealed class WorkflowStartDispatchService : IWorkflowStartDispatchService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IWorkflowDefinitionResolver _definitionResolver;
    private readonly IWorkflowPersistence _persistence;
    private readonly AppertureDbContext _db;

    public WorkflowStartDispatchService(
        IWorkflowDefinitionResolver definitionResolver,
        IWorkflowPersistence persistence,
        AppertureDbContext db)
    {
        _definitionResolver = definitionResolver;
        _persistence = persistence;
        _db = db;
    }

    public async ValueTask<WorkflowStartDispatchResult?> StartAsync(StartWorkflowRequest request, CancellationToken cancellationToken = default)
    {
        var definition = await _definitionResolver.GetByIdAsync(request.WorkflowDefinitionId, cancellationToken);
        if (definition is null)
            return null;

        // CTX-2: resolve the occurrence's ResourceContext once, here, before any row is written.
        // Never re-derived later from current ownership. A caller-supplied value (e.g. the firing
        // Schedule's context) wins; otherwise derive from the Integration already being validated
        // below — no extra query. Contextless (no Integration, no supplied value) stays null.
        var resourceContextId = request.ResourceContextId;

        if (!string.IsNullOrWhiteSpace(request.IntegrationId))
        {
            var integ = await _db.Integrations.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == request.IntegrationId, cancellationToken);
            if (integ is null)
                throw new InvalidOperationException($"Integration '{request.IntegrationId}' was not found.");
            if (!string.Equals(integ.ModuleId, definition.ModuleId, StringComparison.Ordinal))
                throw new InvalidOperationException("The integration's module does not match this workflow's module.");
            if (integ.State != (int)Core.Domain.Integration.IntegrationState.Active)
                throw new InvalidOperationException($"Integration '{request.IntegrationId}' is not active.");

            resourceContextId ??= integ.ResourceContextId;
        }

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await _db.WorkflowStartRequests.AsNoTracking()
                .FirstOrDefaultAsync(x => x.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is not null)
                return Replay(existing);
        }

        // AUD-1.3 (design gate §13.4): inside an audited unit of work the start joins the unit's transaction, so the start
        // request and its audit row commit together, and the unit owns the commit, verification and any rerun. A failed insert
        // is rolled back to the savepoint EF takes around SaveChanges, which leaves the unit's transaction usable.
        if (_db.Database.IsRelational() && _db.Database.CurrentTransaction is not null)
            return await PersistJoinedAsync(request, resourceContextId, cancellationToken);

        // EF Core SQL retry execution strategy does not allow user-initiated transactions
        // unless the whole unit of work is wrapped inside the execution strategy.
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = _db.Database.IsRelational()
                ? await _db.Database.BeginTransactionAsync(cancellationToken)
                : null;

            var rows = AddRows(request, resourceContextId);
            try
            {
                await _db.SaveChangesAsync(cancellationToken);

                if (tx is not null)
                    await tx.CommitAsync(cancellationToken);

                return rows.Result;
            }
            catch (DbUpdateException ex) when (IsUniqueIdempotencyViolation(ex, request.IdempotencyKey))
            {
                // Another concurrent request won the race; return the existing run for this idempotency key. Our rows are
                // no longer tracked, so no later save on this context can flush them.
                if (tx is not null)
                    await tx.RollbackAsync(cancellationToken);
                foreach (var row in rows.Entities)
                    _db.Entry(row).State = EntityState.Detached;

                var existing = await _db.WorkflowStartRequests.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.IdempotencyKey == request.IdempotencyKey, cancellationToken);
                if (existing is null)
                    throw;

                return Replay(existing);
            }
        });
    }

    private async ValueTask<WorkflowStartDispatchResult?> PersistJoinedAsync(
        StartWorkflowRequest request,
        string? resourceContextId,
        CancellationToken cancellationToken)
    {
        var rows = AddRows(request, resourceContextId);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return rows.Result;
        }
        catch (DbUpdateException ex) when (IsUniqueIdempotencyViolation(ex, request.IdempotencyKey))
        {
            // Another concurrent request won the race. Our rows were rolled back to the savepoint; stop tracking them, which
            // leaves the unit's other pending changes alone, and report the earlier run for this idempotency key.
            foreach (var row in rows.Entities)
                _db.Entry(row).State = EntityState.Detached;

            var existing = await _db.WorkflowStartRequests.AsNoTracking()
                .FirstOrDefaultAsync(x => x.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is null)
                throw;

            return Replay(existing);
        }
    }

    private static WorkflowStartDispatchResult Replay(WorkflowStartRequestEntity existing) =>
        new(
            new OperationRunId(existing.RunId),
            new WorkflowInstanceId(existing.WorkflowInstanceId),
            new WorkflowDefinitionId(existing.WorkflowDefinitionId),
            WorkflowLifecycleStatusNames.Requested,
            IsReplay: true,
            ResourceContextId: existing.ResourceContextId);

    /// <summary>
    /// Adds the instance, the run, the start request and the first lifecycle event (persisted atomically, to avoid orphaned
    /// state under failures). Nothing is saved here.
    /// </summary>
    private (WorkflowStartDispatchResult Result, IReadOnlyList<object> Entities) AddRows(
        StartWorkflowRequest request,
        string? resourceContextId)
    {
        var now = DateTimeOffset.UtcNow;
        var instanceId = new WorkflowInstanceId(NewId());
        var runId = new OperationRunId(NewId());

        var instance = new WorkflowInstanceEntity
        {
            Id = instanceId.Value,
            DefinitionId = request.WorkflowDefinitionId.Value,
            Status = WorkflowLifecycleStatusNames.Requested,
            CreatedAt = now,
            UpdatedAt = now,
            CorrelationKey = request.CorrelationId,
            IntegrationId = request.IntegrationId,
            ProcedureId = request.ProcedureId,
            CurrentStepName = null,
            Version = 0,
            ResourceContextId = resourceContextId
        };
        var run = new OperationRunEntity
        {
            Id = runId.Value,
            WorkflowInstanceId = instanceId.Value,
            DefinitionId = request.WorkflowDefinitionId.Value,
            Status = WorkflowLifecycleStatusNames.Requested,
            CreatedAt = now,
            CompletedAt = null,
            CorrelationKey = request.CorrelationId,
            RetryOfRunId = request.RetryOfRunId,
            IntegrationId = request.IntegrationId,
            ProcedureId = request.ProcedureId,
            ExecutionOrigin = request.ExecutionOrigin,
            ResourceContextId = resourceContextId
        };
        var startRequest = new WorkflowStartRequestEntity
        {
            RunId = runId.Value,
            WorkflowInstanceId = instanceId.Value,
            WorkflowDefinitionId = request.WorkflowDefinitionId.Value,
            ParametersJson = SerializeParameters(request.Parameters),
            InputSourcesJson = InputSources.ToJson(request.InputSources),
            IdempotencyKey = request.IdempotencyKey,
            CorrelationId = request.CorrelationId,
            IntegrationId = request.IntegrationId,
            ProcedureId = request.ProcedureId,
            CreatedAt = now,
            RequestedBy = request.RequestedBy,
            Status = WorkflowLifecycleStatusNames.Requested,
            ClaimedAt = null,
            ClaimedBy = null,
            LastError = null,
            ResourceContextId = resourceContextId
        };
        var lifecycle = new WorkflowLifecycleEventEntity
        {
            RunId = runId.Value,
            WorkflowInstanceId = instanceId.Value,
            WorkflowDefinitionId = request.WorkflowDefinitionId.Value,
            EventType = WorkflowLifecycleEventNames.Dispatched,
            FromStatus = null,
            ToStatus = WorkflowLifecycleStatusNames.Requested,
            OccurredAt = now,
            RelatedRunId = request.RetryOfRunId,
            StepName = null,
            DetailsJson = null
        };

        _db.WorkflowInstances.Add(instance);
        _db.OperationRuns.Add(run);
        _db.WorkflowStartRequests.Add(startRequest);
        _db.WorkflowLifecycleEvents.Add(lifecycle);

        return (
            new WorkflowStartDispatchResult(
                runId,
                instanceId,
                request.WorkflowDefinitionId,
                WorkflowLifecycleStatusNames.Requested,
                IsReplay: false,
                ResourceContextId: resourceContextId),
            [instance, run, startRequest, lifecycle]);
    }

    private static string NewId() => Guid.NewGuid().ToString("N")[..24];

    /// <summary>
    /// Persists start parameters as a JSON object (ADR-0031). Not a stable key-order contract; same approach as <see cref="OperationStartDispatchService"/>.
    /// </summary>
    private static string? SerializeParameters(IReadOnlyDictionary<string, object?>? parameters)
    {
        if (parameters is null || parameters.Count == 0)
            return null;
        return JsonSerializer.Serialize(parameters, JsonOptions);
    }

    private static bool IsUniqueIdempotencyViolation(DbUpdateException ex, string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return false;

        // Only a duplicate on the idempotency index means a concurrent request with this key committed first. Any other
        // duplicate keeps its own meaning and propagates.
        return SqlUniqueKeyViolation.IsOnIndex(ex, "IX_WorkflowStartRequests_IdempotencyKey");
    }
}
