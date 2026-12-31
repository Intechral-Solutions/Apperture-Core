using System.Text.Json;
using Apperture.Core.Application;
using Apperture.Core.Application.ControlFacade;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Audit;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Workflow;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Engine.Claims;
using Apperture.RuntimePlane.Engine.PlatformEvents;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Apperture.RuntimePlane.Engine;

/// <summary>
/// Processes persisted operation start requests (claim + execute + lifecycle updates).
/// Intended for instance-plane worker hosts. Definition resolution at process boundaries is lifecycle-governed (Epic 27 — Epic27-Execution-Surface-Inventory.md).
/// </summary>
public sealed class OperationStartRequestProcessor
{
    private const string SupportingFailureMessage = "Execution failed. See failure summary for operator-safe diagnostics.";

    private readonly AppertureDbContext _db;
    private readonly IWorkflowExecutor _executor;
    private readonly IOperationRegistryService _operationRegistry;
    private readonly IModuleRegistryService? _moduleRegistry;
    private readonly IAuditService? _audit;
    private readonly ILogger? _logger;
    private readonly StepExecutionOptions _steps;
    private readonly IIntegrationSettingsResolver? _settings;
    private readonly StartClaims<OperationStartRequestEntity> _claims;

    private readonly IntegrationExecutionOptions? _integrationExecution;
    private readonly ExecutionLifecyclePlatformEventEmitter? _lifecycleEmitter;
    private readonly IProcedureRegistryService? _procedures;

    public OperationStartRequestProcessor(
        AppertureDbContext db,
        IWorkflowExecutor executor,
        IOperationRegistryService operationRegistry,
        string workerId,
        IOptions<OperationStartRequestLeaseOptions> leaseOptions,
        IProcedureRegistryService? procedures,
        ILogger? logger = null,
        IModuleRegistryService? moduleRegistry = null,
        IAuditService? audit = null,
        IOptions<IntegrationExecutionOptions>? integrationExecution = null,
        ExecutionLifecyclePlatformEventEmitter? lifecycleEmitter = null,
        IOptions<StepExecutionOptions>? stepExecution = null,
        IIntegrationSettingsResolver? settings = null)
    {
        _db = db;
        _executor = executor;
        _operationRegistry = operationRegistry;
        _steps = stepExecution?.Value ?? new StepExecutionOptions();
        _settings = settings;
        _claims = new StartClaims<OperationStartRequestEntity>(db, StartClaimSql.OperationTable, workerId, leaseOptions.Value, _steps, logger);
        _logger = logger;
        _moduleRegistry = moduleRegistry;
        _audit = audit;
        _integrationExecution = integrationExecution?.Value;
        _lifecycleEmitter = lifecycleEmitter;
        _procedures = procedures;
    }

    /// <summary>Takes the run if it is free. Every claim, also a second one by the same worker, ends the one before it.</summary>
    public Task<bool> TryClaimAsync(string runId, CancellationToken cancellationToken = default) =>
        _claims.TryClaimAsync(runId, cancellationToken);

    /// <summary>
    /// Runs a claimed operation to its end or until the claim is lost, saving each change on its own. See
    /// <see cref="WorkflowStartRequestProcessor.ProcessClaimedAsync"/>: an operation is a run of one step under the same rules.
    /// </summary>
    public async Task ProcessClaimedAsync(string runId, CancellationToken cancellationToken = default)
    {
        if (_claims.Take(runId) is not { } claim)
            return;

        try
        {
            await ProcessAsync(claim, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await _claims.HandOverAsync(claim);
            throw;
        }
    }

    private async Task ProcessAsync(StartClaim claim, CancellationToken cancellationToken)
    {
        var begun = await _claims.SaveAsync(claim, BeginAsync, cancellationToken);
        if (!begun.Held || begun.Value is not { } rows)
            return;

        OperationDefinition definition;
        try
        {
            definition = await ResolveDefinitionOrThrowAsync(rows.Request.OperationDefinitionId, cancellationToken);
            if (string.IsNullOrWhiteSpace(definition.ModuleId))
                throw new InvalidOperationException($"Operation definition '{definition.Id.Value}' must have a module id for step execution.");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            await FailAsync(claim, ex, step: null, events: null, cancellationToken);
            return;
        }

        var stepName = definition.Name; // MVP contract: operation name == single handler step name.
        var ofIntegration = await StepTimeLimits.OfIntegrationAsync(
            _settings,
            IntegrationOf(rows.Request, rows.Run),
            definition.ModuleId,
            StepTimeLimitSettings.KeyOfOperation(definition.Id.Value),
            _logger,
            cancellationToken);

        // Read before the step begins: a worker that stops while reading has not interrupted anything.
        IReadOnlyDictionary<string, object?>? parameters = null;
        Exception? unreadable = null;
        try
        {
            var inputs = await LaunchInputs.ForOperationAsync(_procedures, definition, rows.Request.ProcedureId, cancellationToken);
            parameters = InputReading.ReadAcceptedRequest(rows.Request.ParametersJson, inputs);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            unreadable = ex;
        }

        var repeats = definition.SafeToRepeat ? definition.RepeatLimit ?? StepRepeats.Default : 0;
        var begin = await _claims.SaveAsync(
            claim, (request, token) => StartStepAsync(request, stepName, repeats, token), cancellationToken);
        if (!begin.Held)
            return;
        if (begin.Value.Confirmed is { } confirmed)
            await AnnounceCompletedAsync(confirmed, definition, null);
        if (begin.Value.Held is { } held)
            await AnnounceHeldAsync(held, definition.ModuleId);
        if (begin.Value.Started is not { } step)
            return;

        if (unreadable is not null)
        {
            await FailAsync(claim, unreadable, step, events: null, cancellationToken);
            return;
        }

        var limit = StepTimeLimits.Choose(ofIntegration, definition.TimeLimit, _steps);
        var run = await RunStepAsync(claim, definition, step, limit, parameters, cancellationToken);
        if (run is { End: StepEnd.Threw or StepEnd.Interrupted, Error: StepOutcomeUnknownException unknown })
        {
            await HoldStepAsync(claim, step, run, definition.ModuleId, unknown, cancellationToken);
            return;
        }

        if (run.End == StepEnd.Interrupted)
        {
            // A step that is still going on must not meet another worker's attempt, so its claim is not handed over.
            if (!run.StillRunning)
                cancellationToken.ThrowIfCancellationRequested();
            return;
        }

        if (run.End == StepEnd.Cancelled)
        {
            await CancelStepAsync(claim, step, run, cancellationToken);
            return;
        }

        if (run.End is StepEnd.Threw or StepEnd.TimedOut)
        {
            var error = run.End == StepEnd.TimedOut ? new StepTimeLimitException(stepName, limit, run.StillRunning, run.Error) : run.Error!;
            await FailAsync(claim, error, step, run.Events, cancellationToken);
            return;
        }

        // The step is done, so its outcome is saved even while the worker is stopping.
        ClaimedSave<OperationRows?> saved;
        try
        {
            saved = await _claims.SaveOutcomeAsync(claim, (request, token) => CompleteAsync(request, step, run, token), cancellationToken);
        }
        // Out of retries means that the database could not be reached, so nothing is known to be wrong with the result.
        catch (Exception ex) when (ex is not RetryLimitExceededException)
        {
            await FailAsync(claim, new StepResultNotSavedException(stepName, ex), step, events: null, cancellationToken);
            return;
        }

        if (saved is not { Held: true, Value: { } done })
            return;

        await AnnounceCompletedAsync(done, definition, run.Result);
    }

    private async Task AnnounceCompletedAsync(OperationRows done, OperationDefinition definition, object? result)
    {
        LogExecutionContractSignalForSuccess(done.Run.Id, result);
        await TryEmitExecutionLifecycleAsync(
            WorkflowLifecycleStatusNames.Completed,
            done.Run,
            definition.Id.Value,
            definition.ModuleId,
            done.Request,
            done.Instance,
            failedStepName: null,
            failureException: null,
            CancellationToken.None);
    }

    private sealed record OperationRows(OperationStartRequestEntity Request, OperationInstanceEntity Instance, OperationRunEntity Run);

    private sealed record StartedStep(OperationRows Rows, string Name, int Attempt);

    private sealed record HeldStep(OperationRows Rows, string Name, int Attempt, string Reason);

    /// <summary>
    /// What happened when the step was about to begin. <c>Confirmed</c> is a run that is complete because an operator confirmed its step. All
    /// empty when the run was cancelled.
    /// </summary>
    private sealed record StepBegin(StartedStep? Started = null, HeldStep? Held = null, OperationRows? Confirmed = null);

    private async Task<OperationRows> LoadAsync(OperationStartRequestEntity request, CancellationToken cancellationToken) =>
        new(request,
            await _db.OperationInstances.SingleAsync(x => x.Id == request.OperationInstanceId, cancellationToken),
            await _db.OperationRuns.SingleAsync(x => x.Id == request.RunId, cancellationToken));

    /// <summary>Moves a claimed run into running: a new start, or the recovery of a run whose worker is gone. Null when there is nothing to run.</summary>
    private async Task<OperationRows?> BeginAsync(OperationStartRequestEntity request, CancellationToken cancellationToken)
    {
        var instance = await _db.OperationInstances.FirstOrDefaultAsync(x => x.Id == request.OperationInstanceId, cancellationToken);
        var run = await _db.OperationRuns.FirstOrDefaultAsync(x => x.Id == request.RunId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        if (instance is null || run is null)
        {
            request.Status = WorkflowLifecycleStatusNames.Failed;
            request.LastError = "Missing OperationInstance or OperationRun record for start request.";
            request.ReleaseClaim();
            if (run is not null)
            {
                run.Status = WorkflowLifecycleStatusNames.Failed;
                run.CompletedAt = now;
            }

            return null;
        }

        var rows = new OperationRows(request, instance, run);
        if (string.Equals(instance.Status, WorkflowLifecycleStatusNames.Running, StringComparison.Ordinal))
        {
            var open = await _db.OperationStepInstances
                .Where(x => x.OperationInstanceId == instance.Id && x.Status == WorkflowLifecycleStatusNames.Running)
                .ToListAsync(cancellationToken);
            foreach (var step in open)
            {
                step.Status = WorkflowLifecycleStatusNames.Interrupted;
                step.EndedAt = now;
                step.Error = InterruptedRuns.StepMessage;
            }

            await InterruptedRuns.CloseItemGroupsAsync(_db, run.Id, now, cancellationToken);
            instance.Version += 1;
            AddEvent(rows, OperationLifecycleEventNames.Recovered, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Running, instance.CurrentStepName, now);
        }
        else if (string.Equals(instance.Status, WorkflowLifecycleStatusNames.Held, StringComparison.Ordinal))
        {
            instance.Version += 1;
            AddEvent(rows, OperationLifecycleEventNames.Resumed, WorkflowLifecycleStatusNames.Held, WorkflowLifecycleStatusNames.Running, instance.CurrentStepName, now);
        }
        else
        {
            AddEvent(rows, OperationLifecycleEventNames.Started, WorkflowLifecycleStatusNames.Requested, WorkflowLifecycleStatusNames.Running, null, now);
        }

        instance.Status = WorkflowLifecycleStatusNames.Running;
        instance.UpdatedAt = now;
        run.Status = WorkflowLifecycleStatusNames.Running;

        // Cooperative cancel: if cancel was requested before execution begins, mark cancelled and stop.
        if (await IsCancelRequestedAsync(request.RunId, cancellationToken))
        {
            ApplyCancelled(rows, null);
            return null;
        }

        return rows;
    }

    /// <summary>
    /// Records that the step begins, or that it does not: a cancel was asked for first, an operator must decide about an interrupted attempt, or
    /// an operator confirmed that the step is done.
    /// </summary>
    private async Task<StepBegin> StartStepAsync(
        OperationStartRequestEntity request, string stepName, int repeats, CancellationToken cancellationToken)
    {
        var rows = await LoadAsync(request, cancellationToken);
        if (await IsCancelRequestedAsync(request.RunId, cancellationToken))
        {
            ApplyCancelled(rows, stepName);
            return new StepBegin();
        }

        // An operation has one step, named after the operation. Attempts from before the module renamed it are attempts at the same step.
        var attempts = await _db.OperationStepInstances
            .Where(x => x.OperationInstanceId == rows.Instance.Id)
            .ToListAsync(cancellationToken);
        var latest = attempts.MaxBy(x => x.Attempt);
        switch (InterruptedRuns.Decide(attempts, repeats))
        {
            case StepStart.Skip:
                return new StepBegin(Confirmed: await FinishAsync(rows, stepName, RunOutputCapture.TryCapture(null), cancellationToken));
            case StepStart.Hold:
                var reason = repeats > 0 ? RunHoldReasonNames.InterruptedRepeatedly : RunHoldReasonNames.Interrupted;
                return new StepBegin(Held: ApplyHeld(rows, latest!.StepName, latest.Attempt, reason));
        }

        var attempt = latest is null ? 0 : latest.Attempt + 1; // The first attempt of an operation has always been 0.
        rows.Instance.CurrentStepName = stepName;
        rows.Instance.Version += 1;
        _db.OperationStepInstances.Add(new OperationStepInstanceEntity
        {
            OperationInstanceId = rows.Instance.Id,
            StepName = stepName,
            Attempt = attempt,
            Status = WorkflowLifecycleStatusNames.Running,
            StartedAt = DateTimeOffset.UtcNow
        });
        return new StepBegin(new StartedStep(rows, stepName, attempt));
    }

    private string? IntegrationOf(OperationStartRequestEntity request, OperationRunEntity run) =>
        request.IntegrationId ?? run.IntegrationId ?? _integrationExecution?.DefaultIntegrationId;

    private Task<StepRun> RunStepAsync(
        StartClaim claim,
        OperationDefinition definition,
        StartedStep step,
        TimeSpan limit,
        IReadOnlyDictionary<string, object?>? parameters,
        CancellationToken stopping)
    {
        var (request, instance, run) = step.Rows;

        // Reuse the existing workflow step executor pipeline to invoke exactly one module step handler.
        var asWorkflow = new WorkflowDefinition(
            new WorkflowDefinitionId(definition.Id.Value),
            definition.Name,
            definition.ModuleId,
            new[] { step.Name },
            WorkflowCategory.Command);
        var asInstance = new WorkflowInstance(
            new WorkflowInstanceId(instance.Id),
            new WorkflowDefinitionId(definition.Id.Value),
            instance.Status,
            instance.CreatedAt,
            instance.UpdatedAt,
            instance.CorrelationKey,
            instance.CurrentStepName,
            instance.Version);
        var integrationScope = IntegrationOf(request, run);
        string? scheduleId = ControlFacade.TryParseScheduleId(instance.CorrelationKey, out var parsed) ? parsed : null;
        return _claims.RunStepAsync(
            claim,
            step.Name,
            limit,
            (db, token) => db.OperationCancelRequests.AnyAsync(x => x.RunId == claim.RunId, token),
            (events, token) => _executor.ExecuteStepAsync(
                asWorkflow,
                step.Name,
                asInstance,
                parameters,
                integrationScope,
                new ClaimedStepExecutionScope(claim, events)
                {
                    RunId = run.Id,
                    ProcedureId = request.ProcedureId,
                    ScheduleId = scheduleId,
                    CorrelationId = request.CorrelationId,
                    CausationId = PlatformEventScopeCorrelation.CausationFromRunId(run.Id),
                    ResourceContextId = run.ResourceContextId,
                    Attempt = step.Attempt + 1
                },
                token),
            stopping);
    }

    /// <summary>Saves the step's outcome and events with the end of the run. Null when a cancel arrived first: cancelled is preferred over completed.</summary>
    private async Task<OperationRows?> CompleteAsync(
        OperationStartRequestEntity request, StartedStep step, StepRun stepRun, CancellationToken cancellationToken)
    {
        var rows = await LoadAsync(request, cancellationToken);
        var stepRow = await FindStepAsync(step, cancellationToken);
        stepRow.Status = WorkflowLifecycleStatusNames.Completed;
        stepRow.EndedAt = DateTimeOffset.UtcNow;
        stepRow.Error = null;
        await StepEvents.AddAsync(_db, stepRun.Events.All, cancellationToken);
        return await FinishAsync(rows, step.Name, RunOutputCapture.TryCapture(stepRun.Result), cancellationToken);
    }

    /// <summary>Ends a run whose step is done. Null when a cancel arrived first: cancelled is preferred over completed.</summary>
    private async Task<OperationRows?> FinishAsync(
        OperationRows rows, string stepName, RunOutputCaptureResult capture, CancellationToken cancellationToken)
    {
        var (request, instance, run) = rows;
        var now = DateTimeOffset.UtcNow;
        if (await IsCancelRequestedAsync(request.RunId, cancellationToken))
        {
            ApplyCancelled(rows, stepName);
            return null;
        }

        instance.CurrentStepName = null;
        instance.Status = WorkflowLifecycleStatusNames.Completed;
        instance.UpdatedAt = now;
        run.Status = WorkflowLifecycleStatusNames.Completed;
        run.CompletedAt = now;
        request.Status = WorkflowLifecycleStatusNames.Completed;
        request.ReleaseClaim();
        request.LastError = null;

        run.CapturedOutputJson = capture.CapturedOutputJson;
        run.CapturedOutputSummary = capture.CapturedOutputSummary;
        run.CapturedOutputStatus = capture.CapturedOutputStatus;
        run.CapturedOutputVersion = capture.CapturedOutputVersion;
        run.CapturedOutputDisplayPolicy = capture.CapturedOutputDisplayPolicy;

        await RejectQueuedCancelRequestsAsync(request.RunId, cancellationToken);
        AddEvent(rows, OperationLifecycleEventNames.Completed, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Completed, null, now);
        return rows;
    }

    private async Task FailAsync(StartClaim claim, Exception ex, StartedStep? step, StepEventBuffer? events, CancellationToken stopping)
    {
        _logger?.LogError(ex, "Operation start execution failed. RunId={RunId}", claim.RunId);
        LogExecutionContractSignalForFailure(claim.RunId, ex);
        var failure = RunFailureCapture.TryCapture(ex);
        var saved = await _claims.SaveProblemAsync(
            claim,
            step?.Name,
            events,
            async (request, token) =>
            {
                var rows = await LoadAsync(request, token);
                var now = DateTimeOffset.UtcNow;
                if (step is not null)
                {
                    var stepRow = await FindStepAsync(step, token);
                    stepRow.Status = WorkflowLifecycleStatusNames.Failed;
                    stepRow.EndedAt = now;
                    stepRow.Error = ex is StepTimeLimitException ? ex.Message : SupportingFailureMessage;
                    if (ex is StepTimeLimitException)
                        await InterruptedRuns.CloseItemGroupsAsync(_db, claim.RunId, now, token);
                }

                var (_, instance, run) = rows;
                instance.Status = WorkflowLifecycleStatusNames.Failed;
                instance.UpdatedAt = now;
                run.Status = WorkflowLifecycleStatusNames.Failed;
                run.CompletedAt = now;
                run.FailureSummary = failure.FailureSummary;
                run.FailureDiagnosticsJson = failure.FailureDiagnosticsJson;
                run.FailureDiagnosticsStatus = failure.FailureDiagnosticsStatus;
                run.FailureDiagnosticsVersion = failure.FailureDiagnosticsVersion;
                run.FailureDiagnosticsDisplayPolicy = failure.FailureDiagnosticsDisplayPolicy;
                request.Status = WorkflowLifecycleStatusNames.Failed;
                request.ReleaseClaim();
                request.LastError = SupportingFailureMessage;
                AddEvent(rows, OperationLifecycleEventNames.Failed, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Failed, step?.Name, now, failure.FailureDiagnosticsJson);
                return rows;
            },
            stopping);

        if (!saved.Held)
            return;

        await TryAuditDefinitionUnavailableAsync(ex, claim.RunId, saved.Value.Run.ResourceContextId, CancellationToken.None);
        await TryEmitExecutionLifecycleAsync(
            WorkflowLifecycleStatusNames.Failed,
            saved.Value.Run,
            saved.Value.Instance.DefinitionId,
            moduleId: null,
            saved.Value.Request,
            saved.Value.Instance,
            failedStepName: step?.Name,
            failureException: ex,
            CancellationToken.None);
    }

    /// <summary>Ends a run whose step stopped, or was left behind, because a cancel was asked for.</summary>
    private Task CancelStepAsync(StartClaim claim, StartedStep step, StepRun run, CancellationToken stopping) =>
        _claims.SaveProblemAsync(
            claim,
            step.Name,
            run.Events,
            async (request, token) =>
            {
                var now = DateTimeOffset.UtcNow;
                var stepRow = await FindStepAsync(step, token);
                stepRow.Status = WorkflowLifecycleStatusNames.Cancelled;
                stepRow.EndedAt = now;
                stepRow.Error = InterruptedRuns.CancelledStepMessage(run.StillRunning);
                await InterruptedRuns.CloseItemGroupsAsync(_db, claim.RunId, now, token);
                ApplyCancelled(await LoadAsync(request, token), step.Name);
                return true;
            },
            stopping);

    /// <summary>Holds a run whose step reported that it cannot tell whether its work was done.</summary>
    private async Task HoldStepAsync(
        StartClaim claim, StartedStep step, StepRun run, string moduleId, StepOutcomeUnknownException unknown, CancellationToken stopping)
    {
        _logger?.LogWarning(unknown, "Step {StepName} cannot tell whether its work was done, so the run is held. RunId={RunId}", step.Name, claim.RunId);
        var saved = await _claims.SaveProblemAsync(
            claim,
            step.Name,
            run.Events,
            async (request, token) =>
            {
                var rows = await LoadAsync(request, token);
                var now = DateTimeOffset.UtcNow;
                var stepRow = await FindStepAsync(step, token);
                stepRow.Status = WorkflowLifecycleStatusNames.Interrupted;
                stepRow.EndedAt = now;
                stepRow.Error = unknown.Message;
                await InterruptedRuns.CloseItemGroupsAsync(_db, claim.RunId, now, token);
                if (await IsCancelRequestedAsync(claim.RunId, token))
                {
                    ApplyCancelled(rows, step.Name);
                    return null;
                }

                return ApplyHeld(rows, step.Name, step.Attempt, RunHoldReasonNames.OutcomeUnknown);
            },
            stopping);
        if (saved is { Held: true, Value: { } held })
            await AnnounceHeldAsync(held, moduleId);
    }

    private HeldStep ApplyHeld(OperationRows rows, string stepName, int attempt, string reason)
    {
        var (request, instance, run) = rows;
        var now = DateTimeOffset.UtcNow;
        request.Status = WorkflowLifecycleStatusNames.Held;
        request.LastError = null;
        request.ReleaseClaim();
        instance.Status = WorkflowLifecycleStatusNames.Held;
        instance.CurrentStepName = stepName;
        instance.Version += 1;
        instance.UpdatedAt = now;
        run.Status = WorkflowLifecycleStatusNames.Held;
        run.HoldReason = reason;
        AddEvent(
            rows, OperationLifecycleEventNames.Held, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Held, stepName, now,
            JsonSerializer.Serialize(new { reason, attempt }));
        return new HeldStep(rows, stepName, attempt, reason);
    }

    private async Task AnnounceHeldAsync(HeldStep held, string? moduleId)
    {
        if (_lifecycleEmitter is null)
            return;

        var (request, instance, run) = held.Rows;
        await _lifecycleEmitter.TryEmitHeldAsync(
            new ExecutionHeldContext(
                RunId: run.Id,
                ExecutionKind: "operation",
                DefinitionId: instance.DefinitionId,
                StepName: held.Name,
                Attempt: held.Attempt,
                HoldReason: held.Reason,
                HeldAtUtc: DateTimeOffset.UtcNow,
                IntegrationId: request.IntegrationId ?? run.IntegrationId,
                ModuleId: moduleId,
                ProcedureId: request.ProcedureId,
                ScheduleId: ControlFacade.TryParseScheduleId(instance.CorrelationKey, out var scheduleId) ? scheduleId : null,
                CorrelationId: request.CorrelationId,
                CausationId: PlatformEventScopeCorrelation.CausationFromRunId(run.Id),
                ResourceContextId: run.ResourceContextId),
            CancellationToken.None);
    }

    private Task<OperationStepInstanceEntity> FindStepAsync(StartedStep step, CancellationToken cancellationToken)
    {
        var instanceId = step.Rows.Instance.Id;
        return _db.OperationStepInstances.SingleAsync(
            x => x.OperationInstanceId == instanceId && x.StepName == step.Name && x.Attempt == step.Attempt, cancellationToken);
    }

    private void AddEvent(
        OperationRows rows, string eventType, string fromStatus, string toStatus, string? stepName, DateTimeOffset occurredAt, string? detailsJson = null) =>
        _db.OperationLifecycleEvents.Add(new OperationLifecycleEventEntity
        {
            RunId = rows.Run.Id,
            OperationInstanceId = rows.Instance.Id,
            OperationDefinitionId = rows.Instance.DefinitionId,
            EventType = eventType,
            FromStatus = fromStatus,
            ToStatus = toStatus,
            OccurredAt = occurredAt,
            RelatedRunId = rows.Run.RetryOfRunId,
            StepName = stepName,
            DetailsJson = detailsJson
        });

    private async ValueTask TryEmitExecutionLifecycleAsync(
        string terminalStatus,
        OperationRunEntity run,
        string definitionId,
        string? moduleId,
        OperationStartRequestEntity request,
        OperationInstanceEntity instance,
        string? failedStepName,
        Exception? failureException,
        CancellationToken cancellationToken)
    {
        if (_lifecycleEmitter is null)
            return;

        string? scheduleId = null;
        if (ControlFacade.TryParseScheduleId(instance.CorrelationKey, out var parsedSchedule))
            scheduleId = parsedSchedule;

        var integrationId = request.IntegrationId ?? run.IntegrationId;

        await _lifecycleEmitter.TryEmitTerminalAsync(
            new ExecutionLifecycleTerminalContext(
                RunId: run.Id,
                TerminalStatus: terminalStatus,
                ExecutionKind: "operation",
                DefinitionId: definitionId,
                IntegrationId: integrationId,
                ModuleId: moduleId,
                ProcedureId: request.ProcedureId,
                ScheduleId: scheduleId,
                CorrelationId: request.CorrelationId,
                CausationId: PlatformEventScopeCorrelation.CausationFromRunId(run.Id),
                ResourceContextId: run.ResourceContextId,
                StartedAtUtc: run.CreatedAt,
                CompletedAtUtc: run.CompletedAt ?? DateTimeOffset.UtcNow,
                StepCount: 1,
                FailedStepName: failedStepName,
                FailureSummary: run.FailureSummary,
                FailureCode: ResolveFailureCode(failureException),
                ExceptionType: failureException?.GetType().Name),
            cancellationToken);
    }

    private static string? ResolveFailureCode(Exception? ex) =>
        ex switch
        {
            null => null,
            OperatorExecutionFailureException => "operator_execution_failure",
            DefinitionNotExecutableException => "definition_not_executable",
            StepHandlerNotFoundException => StepHandlerNotFoundException.FailureCode,
            InputReadException => InputReadException.FailureCode,
            StepResultNotSavedException => StepResultNotSavedException.FailureCode,
            StepTimeLimitException => StepTimeLimitException.FailureCode,
            _ => "unhandled_exception",
        };

    private void LogExecutionContractSignalForSuccess(string runId, object? result)
    {
        var declared = result is OperatorExecutionResult || result is OperatorRunOutput;
        if (declared)
        {
            _logger?.LogDebug(
                "Execution contract signal: declared success path. RunId={RunId} ExecutionContractPath={ExecutionContractPath}",
                runId,
                "declared");
            return;
        }

        _logger?.LogWarning(
            "Execution contract signal: legacy success path. RunId={RunId} ExecutionContractPath={ExecutionContractPath}",
            runId,
            "legacy");
    }

    private void LogExecutionContractSignalForFailure(string runId, Exception ex)
    {
        if (ex is OperatorExecutionFailureException)
        {
            _logger?.LogDebug(
                "Execution contract signal: declared failure path. RunId={RunId} ExecutionContractPath={ExecutionContractPath}",
                runId,
                "declared");
            return;
        }

        _logger?.LogWarning(
            "Execution contract signal: legacy failure path. RunId={RunId} ExecutionContractPath={ExecutionContractPath}",
            runId,
            "legacy");
    }

    private async Task<bool> IsCancelRequestedAsync(string runId, CancellationToken cancellationToken)
    {
        return await _db.OperationCancelRequests.AsNoTracking()
            .AnyAsync(x => x.RunId == runId, cancellationToken);
    }

    private async Task RejectQueuedCancelRequestsAsync(string runId, CancellationToken cancellationToken)
    {
        // MVP: if we reach a terminal state, it's safe to ignore any queued cancel requests.
        // Remove them to avoid repeatedly re-checking for "cancel requested" in subsequent polls.
        var queued = await _db.OperationCancelRequests
            .Where(x => x.RunId == runId)
            .ToListAsync(cancellationToken);
        if (queued.Count > 0)
            _db.OperationCancelRequests.RemoveRange(queued);
    }

    private void ApplyCancelled(OperationRows rows, string? stepName)
    {
        var (request, instance, run) = rows;
        var now = DateTimeOffset.UtcNow;
        request.Status = WorkflowLifecycleStatusNames.Cancelled;
        request.ReleaseClaim();
        request.LastError = null;
        instance.Status = WorkflowLifecycleStatusNames.Cancelled;
        instance.CurrentStepName = null;
        instance.UpdatedAt = now;
        instance.Version += 1;
        run.Status = WorkflowLifecycleStatusNames.Cancelled;
        run.CompletedAt = now;
        AddEvent(rows, OperationLifecycleEventNames.Cancelled, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Cancelled, stepName, now);
    }

    private async ValueTask TryAuditDefinitionUnavailableAsync(
        Exception ex, string runId, string? resourceContextId, CancellationToken cancellationToken)
    {
        if (_audit is null || ex is not DefinitionNotExecutableException dne)
            return;

        try
        {
            await _audit.AppendAsync(
                new AuditRecord(
                    new AuditRecordId(Guid.NewGuid().ToString("N")),
                    new ActorId("system-worker"),
                    LifecycleExecutionAuditActionNames.OperationRunDefinitionUnavailable,
                    Resource: null,
                    Outcome: "Blocked",
                    Timestamp: DateTimeOffset.UtcNow,
                    new CorrelationId(runId),
                    $"runId={runId};definitionId={dne.DefinitionId};kind={dne.Kind};message={dne.Message}",
                    RunId: runId,
                    ResourceContextId: resourceContextId),
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // best-effort audit
        }
    }

    private async ValueTask<OperationDefinition> ResolveDefinitionOrThrowAsync(string operationDefinitionId, CancellationToken cancellationToken)
    {
        var id = new OperationId(operationDefinitionId);
        var definition = await _operationRegistry.GetOperationAsync(id, cancellationToken);
        if (definition is not null)
            return definition;

        if (_moduleRegistry is not null)
        {
            var catalog = await _moduleRegistry.ListModulesAsync(cancellationToken).ConfigureAwait(false);
            foreach (var entry in catalog)
            {
                var hasOp = entry.Descriptor.Contributions.OfType<OperationContributionDescriptor>()
                    .Any(o => string.Equals(o.Id, operationDefinitionId, StringComparison.Ordinal));
                if (hasOp && !entry.EffectivelyActive)
                {
                    throw new DefinitionNotExecutableException(
                        operationDefinitionId,
                        ExecutionDefinitionKind.Operation,
                        "Operation definition is not effectively active for execution (module disabled, invalid, or blocked).");
                }
            }
        }

        throw new DefinitionNotExecutableException(
            operationDefinitionId,
            ExecutionDefinitionKind.Operation,
            $"Unknown operation definition id '{operationDefinitionId}'.");
    }
}
