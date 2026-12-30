using System.Text.Json;
using Apperture.Core.Application.Integration;
using Apperture.Core.Application.RuntimeComposition;
using Apperture.Core.Application.Scheduling;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Audit;
using Apperture.Core.Domain.Environment;
using Apperture.Core.Domain.Integration;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Procedures;
using Apperture.Core.Domain.Scheduling;
using Apperture.Core.Domain.Workflow;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Apperture.RuntimePlane.Dispatch.SqlServer;

/// <summary>
/// Runs one schedule dispatch cycle. Epic 28 (workflow), Epic 29 (operation), Epic 36 (multi-host claim/recover).
/// Multi-host coordination audit: only stale recovery appends <see cref="SchedulerAuditActionNames.ClaimRecovered"/>; new claims are not audited.
/// </summary>
public sealed class ScheduleDispatchRunner : IScheduleDispatchRunner
{
    private const int MaxInputReasonLength = 1500;

    private readonly IScheduleEvaluator _evaluator;
    private readonly IScheduleRepository _repo;
    private readonly ISchedulerLifecycleGuard _guard;
    private readonly IIntegrationRepository _integrations;
    private readonly IWorkflowStartDispatchService _workflowDispatch;
    private readonly IOperationStartDispatchService _operationDispatch;
    private readonly IIntegrationDispatchReadinessEvaluator _readiness;
    private readonly IProcedureRegistryService _procedures;
    private readonly ILaunchInputService _inputs;
    private readonly IAuditService _audit;
    private readonly ISchedulerHostIdentity _hostIdentity;
    private readonly ISchedulerClaimOptions _claimOptions;
    private readonly ILogger<ScheduleDispatchRunner> _logger;

    public ScheduleDispatchRunner(
        IScheduleEvaluator evaluator,
        IScheduleRepository repo,
        ISchedulerLifecycleGuard guard,
        IIntegrationRepository integrations,
        IWorkflowStartDispatchService workflowDispatch,
        IOperationStartDispatchService operationDispatch,
        IIntegrationDispatchReadinessEvaluator readiness,
        IProcedureRegistryService procedures,
        ILaunchInputService inputs,
        IAuditService audit,
        ISchedulerHostIdentity hostIdentity,
        ISchedulerClaimOptions claimOptions,
        ILogger<ScheduleDispatchRunner>? logger = null)
    {
        _evaluator = evaluator;
        _repo = repo;
        _guard = guard;
        _integrations = integrations;
        _workflowDispatch = workflowDispatch;
        _operationDispatch = operationDispatch;
        _readiness = readiness;
        _procedures = procedures;
        _inputs = inputs;
        _audit = audit;
        _hostIdentity = hostIdentity;
        _claimOptions = claimOptions;
        _logger = logger ?? NullLogger<ScheduleDispatchRunner>.Instance;
    }

    /// <summary>
    /// The scheduler's audit rows are best-effort: a dispatch that has happened is not undone because its row could not be
    /// written. The failure is not silent: it is logged with the schedule and the fire it belongs to.
    /// </summary>
    private void LogAuditAppendFailed(Exception exception, ScheduleFireCandidate candidate) =>
        _logger.LogWarning(
            exception,
            "A scheduler audit row could not be recorded for schedule {ScheduleId}, fire {FireUtc:O}. The dispatch itself is not affected.",
            candidate.ScheduleId,
            candidate.FireTimeUtc);

    public async ValueTask<ScheduleDispatchCycleResult> RunCycleAsync(RuntimePlaneId planeId, DateTimeOffset asOfUtc, CancellationToken ct = default)
    {
        var hostId = _hostIdentity.HostId;
        var staleCutoffUtc = asOfUtc.AddMinutes(-_claimOptions.ClaimLeaseMinutes);
        var assignments = await _repo.GetAssignmentsAsync(planeId, ct);

        var due = (await _evaluator.GetDueAsync(planeId, asOfUtc, ct)).Select(NormalizeFireUtc).ToList();
        var stale = (await _repo.GetRecoverableStaleCandidatesAsync(planeId, staleCutoffUtc, ct)).Select(NormalizeFireUtc).ToList();
        // Normalize so the same UTC instant always matches (due vs stale dedup and unique index on ScheduleRuns).
        var candidates = due
            .Concat(stale.Where(s => !due.Any(d => d.ScheduleId == s.ScheduleId && d.FireTimeUtc == s.FireTimeUtc)))
            .ToList();

        return await ProcessCandidatesAsync(
            hostId,
            assignments.Count,
            due.Count,
            stale.Count,
            candidates,
            staleCutoffUtc,
            allowNewClaims: true,
            ct);
    }

    /// <inheritdoc />
    public async ValueTask<ScheduleDispatchCycleResult> RecoverStaleAsync(RuntimePlaneId planeId, DateTimeOffset asOfUtc, CancellationToken ct = default)
    {
        var hostId = _hostIdentity.HostId;
        var staleCutoffUtc = asOfUtc.AddMinutes(-_claimOptions.ClaimLeaseMinutes);
        var assignments = await _repo.GetAssignmentsAsync(planeId, ct);
        // Intentionally do not call GetDueAsync — newly due work must not dispatch on stale-only recovery.
        var stale = (await _repo.GetRecoverableStaleCandidatesAsync(planeId, staleCutoffUtc, ct)).Select(NormalizeFireUtc).ToList();

        return await ProcessCandidatesAsync(
            hostId,
            assignments.Count,
            dueCount: 0,
            stale.Count,
            stale,
            staleCutoffUtc,
            allowNewClaims: false,
            ct);
    }

    private async ValueTask<ScheduleDispatchCycleResult> ProcessCandidatesAsync(
        string hostId,
        int assignmentCount,
        int dueCount,
        int staleCount,
        IReadOnlyList<ScheduleFireCandidate> candidates,
        DateTimeOffset staleCutoffUtc,
        bool allowNewClaims,
        CancellationToken ct)
    {
        var claimed = 0;
        var dispatched = 0;
        var skipped = 0;
        var recovered = 0;

        foreach (var candidate in candidates)
        {
            var (outcome, wasRecovered) = await ProcessDueAsync(candidate, hostId, staleCutoffUtc, allowNewClaims, ct);
            if (wasRecovered)
                recovered++;
            switch (outcome)
            {
                case CycleCandidateOutcome.Skipped:
                    skipped++;
                    break;
                case CycleCandidateOutcome.Claimed:
                    claimed++;
                    break;
                case CycleCandidateOutcome.Dispatched:
                    claimed++;
                    dispatched++;
                    break;
            }
        }

        return new ScheduleDispatchCycleResult(
            claimed,
            dispatched,
            skipped,
            assignmentCount,
            dueCount,
            staleCount,
            candidates.Count,
            recovered,
            hostId);
    }

    private static ScheduleFireCandidate NormalizeFireUtc(ScheduleFireCandidate c) =>
        new(c.ScheduleId, c.AssignmentId, new DateTimeOffset(c.FireTimeUtc.UtcDateTime, TimeSpan.Zero));

    private enum CycleCandidateOutcome
    {
        Skipped,
        Claimed,
        Dispatched
    }

    private async Task<(CycleCandidateOutcome Outcome, bool Recovered)> ProcessDueAsync(
        ScheduleFireCandidate candidate,
        string hostId,
        DateTimeOffset staleCutoffUtc,
        bool allowNewClaims,
        CancellationToken ct)
    {
        var claimed = false;
        var recovered = false;
        ScheduleDefinition? recoveredDefinition = null;

        if (allowNewClaims)
        {
            // CTX-2: resolve the firing Schedule's own ResourceContext once, before the claim is
            // written, and snapshot it onto the ScheduleRun. Never derived from the attached
            // Integration's current ownership (CTX-1 already enforces they match when attached;
            // standalone schedules have no Integration to derive from at all).
            var definitionForClaim = await _repo.GetDefinitionAsync(new ScheduleId(candidate.ScheduleId), ct);
            claimed = await _repo.TryClaimFireAsync(
                candidate.ScheduleId,
                candidate.FireTimeUtc,
                candidate.AssignmentId,
                hostId,
                definitionForClaim?.ResourceContextId?.Value,
                ct);
        }

        if (!claimed)
        {
            claimed = await _repo.TryRecoverStaleClaimAsync(candidate.ScheduleId, candidate.FireTimeUtc, candidate.AssignmentId, hostId, staleCutoffUtc, ct);
            if (claimed)
            {
                recovered = true;
                // Same lookup ProcessDueAsync always needs below once claimed; fetched here (not a
                // new query in the net) so the recovery audit can carry the schedule's own context too.
                recoveredDefinition = await _repo.GetDefinitionAsync(new ScheduleId(candidate.ScheduleId), ct);
                try
                {
                    await _audit.AppendAsync(new AuditRecord(
                        new AuditRecordId(Guid.NewGuid().ToString("N")),
                        new ActorId("system:scheduler"),
                        SchedulerAuditActionNames.ClaimRecovered,
                        Resource: null,
                        Outcome: "recovered",
                        Timestamp: DateTimeOffset.UtcNow,
                        new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                        Details: $"schedule:{candidate.ScheduleId};fire={candidate.FireTimeUtc:O};recovered by host {hostId}",
                        ScheduleId: candidate.ScheduleId,
                        ResourceContextId: recoveredDefinition?.ResourceContextId?.Value
                    ), ct);
                }
                catch (Exception ex) { LogAuditAppendFailed(ex, candidate); }
            }
        }

        if (!claimed)
            return (CycleCandidateOutcome.Skipped, recovered);

        var definition = recoveredDefinition ?? await _repo.GetDefinitionAsync(new ScheduleId(candidate.ScheduleId), ct);
        if (definition is null)
        {
            await CompleteWithOutcomeAsync(candidate, "Failed", "Schedule definition not found", null, ct);
            return (CycleCandidateOutcome.Claimed, recovered);
        }

        if (definition.Target.JobType == ScheduledJobType.WorkflowExecution)
        {
            var outcome = await ProcessWorkflowTargetAsync(definition, candidate, ct);
            return (outcome, recovered);
        }

        if (definition.Target.JobType == ScheduledJobType.ModuleOperationExecution)
        {
            var outcome = await ProcessOperationTargetAsync(definition, candidate, ct);
            return (outcome, recovered);
        }

        await CompleteWithOutcomeAsync(candidate, "Failed", $"Unsupported target type: {definition.Target.JobType}", null, ct);
        return (CycleCandidateOutcome.Claimed, recovered);
    }

    private async Task<CycleCandidateOutcome> ProcessWorkflowTargetAsync(ScheduleDefinition definition, ScheduleFireCandidate candidate, CancellationToken ct)
    {
        if (!await EnsureIntegrationOperationalAsync(definition.IntegrationId, definition.ResourceContextId?.Value, candidate, ct))
            return CycleCandidateOutcome.Claimed;

        if (definition.Target.DefinitionId is not { } definitionId)
        {
            await CompleteWithOutcomeAsync(candidate, "Failed", "Invalid JobConfiguration: missing workflowDefinitionId", null, ct);
            return CycleCandidateOutcome.Claimed;
        }

        var workflowId = new WorkflowDefinitionId(definitionId);
        var choice = await FindProcedureAsync(definition, ct).ConfigureAwait(false);
        // Without knowing the procedure, its readiness cannot be judged. The missing choice is reported below.
        if (choice.Problem is null
            && !await EnsureIntegrationReadyForDispatchAsync(definition.IntegrationId, choice.Procedure?.Id, definition.ResourceContextId?.Value, candidate, ct).ConfigureAwait(false))
            return CycleCandidateOutcome.Claimed;

        var canDispatch = await _guard.CanDispatchWorkflowAsync(workflowId, ct);
        if (!canDispatch)
        {
            await CompleteWithOutcomeAsync(candidate, "BlockedByLifecycle", "Module disabled or definition not executable", null, ct);
            try
            {
                await _audit.AppendAsync(new AuditRecord(
                    new AuditRecordId(Guid.NewGuid().ToString("N")),
                    new ActorId("system:scheduler"),
                    SchedulerAuditActionNames.BlockedByLifecycle,
                    Resource: null,
                    Outcome: "blocked",
                    Timestamp: DateTimeOffset.UtcNow,
                    new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                    Details: $"schedule:{candidate.ScheduleId};Workflow {workflowId.Value} not executable (module disabled or unavailable)",
                    ScheduleId: candidate.ScheduleId,
                    ResourceContextId: definition.ResourceContextId?.Value
                ), ct);
            }
            catch (Exception ex) { LogAuditAppendFailed(ex, candidate); }
            return CycleCandidateOutcome.Claimed;
        }

        var inputs = await ResolveInputsAsync(definition, ProcedureLaunchKind.Workflow, definitionId, choice, ct).ConfigureAwait(false);
        if (!inputs.IsValid)
        {
            await BlockByInputsAsync(candidate, inputs.Message, definition.ResourceContextId?.Value, ct).ConfigureAwait(false);
            return CycleCandidateOutcome.Claimed;
        }

        var request = new StartWorkflowRequest(
            workflowId,
            Parameters: inputs.Values.Count == 0 ? null : inputs.Values,
            IdempotencyKey: $"schedule:{candidate.ScheduleId}:{candidate.FireTimeUtc:O}",
            CorrelationId: $"schedule:{candidate.ScheduleId}",
            RetryOfRunId: null,
            IntegrationId: definition.IntegrationId?.Value,
            ProcedureId: choice.Procedure?.Id,
            ExecutionOrigin: RunExecutionOriginNames.Schedule,
            ResourceContextId: definition.ResourceContextId?.Value,
            RequestedBy: ActorLiterals.SystemScheduler,
            InputSources: inputs.Sources);

        var result = await _workflowDispatch.StartAsync(request, ct);
        if (result is null)
        {
            await CompleteWithOutcomeAsync(candidate, "Failed", "Dispatch returned null", null, ct);
            try
            {
                await _audit.AppendAsync(new AuditRecord(
                    new AuditRecordId(Guid.NewGuid().ToString("N")),
                    new ActorId("system:scheduler"),
                    SchedulerAuditActionNames.Failed,
                    Resource: null,
                    Outcome: "failed",
                    Timestamp: DateTimeOffset.UtcNow,
                    new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                    Details: $"schedule:{candidate.ScheduleId};Workflow start dispatch returned null",
                    ScheduleId: candidate.ScheduleId,
                    ResourceContextId: definition.ResourceContextId?.Value
                ), ct);
            }
            catch (Exception ex) { LogAuditAppendFailed(ex, candidate); }
            return CycleCandidateOutcome.Claimed;
        }

        await CompleteWithOutcomeAsync(candidate, "Dispatched", null, result.RunId.Value, ct);
        try
        {
            await _audit.AppendAsync(new AuditRecord(
                new AuditRecordId(Guid.NewGuid().ToString("N")),
                new ActorId("system:scheduler"),
                SchedulerAuditActionNames.Dispatched,
                Resource: null,
                Outcome: "success",
                Timestamp: DateTimeOffset.UtcNow,
                new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                Details: $"schedule:{candidate.ScheduleId};RunId={result.RunId.Value}",
                ScheduleId: candidate.ScheduleId,
                RunId: result.RunId.Value,
                ResourceContextId: definition.ResourceContextId?.Value
            ), ct);
        }
        catch (Exception ex) { LogAuditAppendFailed(ex, candidate); }

        var now = DateTimeOffset.UtcNow;
        await _repo.UpdateStateAsync(candidate.AssignmentId, new ScheduleStateUpdate(
            NextDueUtc: null,
            LastAttemptedUtc: now,
            LastOutcome: "Dispatched",
            LastOutcomeReason: null,
            LastSuccessfulDispatchUtc: now
        ), ct);
        return CycleCandidateOutcome.Dispatched;
    }

    private async Task<CycleCandidateOutcome> ProcessOperationTargetAsync(ScheduleDefinition definition, ScheduleFireCandidate candidate, CancellationToken ct)
    {
        if (!await EnsureIntegrationOperationalAsync(definition.IntegrationId, definition.ResourceContextId?.Value, candidate, ct))
            return CycleCandidateOutcome.Claimed;

        if (definition.Target.DefinitionId is not { } definitionId)
        {
            await CompleteWithOutcomeAsync(candidate, "Failed", "Invalid JobConfiguration: missing operationDefinitionId", null, ct);
            return CycleCandidateOutcome.Claimed;
        }

        var operationId = new OperationId(definitionId);
        var choice = await FindProcedureAsync(definition, ct).ConfigureAwait(false);
        // Without knowing the procedure, its readiness cannot be judged. The missing choice is reported below.
        if (choice.Problem is null
            && !await EnsureIntegrationReadyForDispatchAsync(definition.IntegrationId, choice.Procedure?.Id, definition.ResourceContextId?.Value, candidate, ct).ConfigureAwait(false))
            return CycleCandidateOutcome.Claimed;

        var canDispatch = await _guard.CanDispatchOperationAsync(operationId, ct);
        if (!canDispatch)
        {
            await CompleteWithOutcomeAsync(candidate, "BlockedByLifecycle", "Module disabled or definition not executable", null, ct);
            try
            {
                await _audit.AppendAsync(new AuditRecord(
                    new AuditRecordId(Guid.NewGuid().ToString("N")),
                    new ActorId("system:scheduler"),
                    SchedulerAuditActionNames.BlockedByLifecycle,
                    Resource: null,
                    Outcome: "blocked",
                    Timestamp: DateTimeOffset.UtcNow,
                    new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                    Details: $"schedule:{candidate.ScheduleId};Operation {operationId.Value} not executable (module disabled or unavailable)",
                    ScheduleId: candidate.ScheduleId,
                    ResourceContextId: definition.ResourceContextId?.Value
                ), ct);
            }
            catch (Exception ex) { LogAuditAppendFailed(ex, candidate); }
            return CycleCandidateOutcome.Claimed;
        }

        var inputs = await ResolveInputsAsync(definition, ProcedureLaunchKind.Operation, definitionId, choice, ct).ConfigureAwait(false);
        if (!inputs.IsValid)
        {
            await BlockByInputsAsync(candidate, inputs.Message, definition.ResourceContextId?.Value, ct).ConfigureAwait(false);
            return CycleCandidateOutcome.Claimed;
        }

        var request = new StartOperationRequest(
            operationId.Value,
            Parameters: inputs.Values.Count == 0 ? null : inputs.Values,
            IdempotencyKey: $"schedule:{candidate.ScheduleId}:{candidate.FireTimeUtc:O}",
            CorrelationId: $"schedule:{candidate.ScheduleId}",
            IntegrationId: definition.IntegrationId?.Value,
            ProcedureId: choice.Procedure?.Id,
            ExecutionOrigin: RunExecutionOriginNames.Schedule,
            ResourceContextId: definition.ResourceContextId?.Value,
            RequestedBy: ActorLiterals.SystemScheduler,
            InputSources: inputs.Sources);

        var result = await _operationDispatch.StartAsync(request, ct);
        if (result is null)
        {
            await CompleteWithOutcomeAsync(candidate, "Failed", "Dispatch returned null", null, ct);
            try
            {
                await _audit.AppendAsync(new AuditRecord(
                    new AuditRecordId(Guid.NewGuid().ToString("N")),
                    new ActorId("system:scheduler"),
                    SchedulerAuditActionNames.Failed,
                    Resource: null,
                    Outcome: "failed",
                    Timestamp: DateTimeOffset.UtcNow,
                    new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                    Details: $"schedule:{candidate.ScheduleId};Operation start dispatch returned null",
                    ScheduleId: candidate.ScheduleId,
                    ResourceContextId: definition.ResourceContextId?.Value
                ), ct);
            }
            catch (Exception ex) { LogAuditAppendFailed(ex, candidate); }
            return CycleCandidateOutcome.Claimed;
        }

        await CompleteWithOutcomeAsync(candidate, "Dispatched", null, result.RunId.Value, ct);
        try
        {
            await _audit.AppendAsync(new AuditRecord(
                new AuditRecordId(Guid.NewGuid().ToString("N")),
                new ActorId("system:scheduler"),
                SchedulerAuditActionNames.Dispatched,
                Resource: null,
                Outcome: "success",
                Timestamp: DateTimeOffset.UtcNow,
                new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                Details: $"schedule:{candidate.ScheduleId};RunId={result.RunId.Value}",
                ScheduleId: candidate.ScheduleId,
                RunId: result.RunId.Value,
                ResourceContextId: definition.ResourceContextId?.Value
            ), ct);
        }
        catch (Exception ex) { LogAuditAppendFailed(ex, candidate); }

        var now = DateTimeOffset.UtcNow;
        await _repo.UpdateStateAsync(candidate.AssignmentId, new ScheduleStateUpdate(
            NextDueUtc: null,
            LastAttemptedUtc: now,
            LastOutcome: "Dispatched",
            LastOutcomeReason: null,
            LastSuccessfulDispatchUtc: now
        ), ct);
        return CycleCandidateOutcome.Dispatched;
    }

    private async Task<bool> EnsureIntegrationReadyForDispatchAsync(
        IntegrationId? integrationId,
        string? procedureId,
        string? resourceContextId,
        ScheduleFireCandidate candidate,
        CancellationToken ct)
    {
        if (integrationId is null)
            return true;

        var readiness = await _readiness
            .EvaluateForDispatchAsync(integrationId, procedureId, ct)
            .ConfigureAwait(false);
        if (readiness is null)
        {
            var missingReason = $"Integration '{integrationId.Value}' was not found.";
            await CompleteWithOutcomeAsync(candidate, "BlockedByReadiness", missingReason, null, ct);
            await AuditBlockedByReadinessAsync(candidate, missingReason, resourceContextId, ct).ConfigureAwait(false);
            return false;
        }

        if (readiness.IsRunnable)
            return true;

        var reason = FormatReadinessBlockReason(readiness, procedureId);
        await CompleteWithOutcomeAsync(candidate, "BlockedByReadiness", reason, null, ct);
        await AuditBlockedByReadinessAsync(candidate, reason, resourceContextId, ct).ConfigureAwait(false);
        return false;
    }

    private async Task AuditBlockedByReadinessAsync(
        ScheduleFireCandidate candidate, string reason, string? resourceContextId, CancellationToken ct)
    {
        try
        {
            await _audit.AppendAsync(new AuditRecord(
                new AuditRecordId(Guid.NewGuid().ToString("N")),
                new ActorId("system:scheduler"),
                SchedulerAuditActionNames.BlockedByReadiness,
                Resource: null,
                Outcome: "blocked",
                Timestamp: DateTimeOffset.UtcNow,
                new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                Details: $"schedule:{candidate.ScheduleId};{reason}",
                ScheduleId: candidate.ScheduleId,
                ResourceContextId: resourceContextId
            ), ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // best-effort audit
            LogAuditAppendFailed(ex, candidate);
        }
    }

    private static string FormatReadinessBlockReason(IntegrationReadinessProjection readiness, string? procedureId)
    {
        var scope = string.IsNullOrWhiteSpace(procedureId)
            ? "integration readiness"
            : $"procedure '{procedureId}' readiness";
        var blocking = readiness.Issues
            .Where(i => string.Equals(i.Severity, IntegrationReadinessIssueSeverity.Blocking.ToString(), StringComparison.Ordinal))
            .Take(3)
            .Select(i => i.Message)
            .ToList();
        if (blocking.Count == 0)
            return $"Schedule dispatch blocked: {scope} is not satisfied.";

        return $"Schedule dispatch blocked ({scope}): {string.Join("; ", blocking)}";
    }

    private async Task<ScheduleProcedureChoice> FindProcedureAsync(ScheduleDefinition definition, CancellationToken ct)
    {
        if (definition.IntegrationId is null)
            return new ScheduleProcedureChoice(null, null);

        var integration = await _integrations.GetByIdAsync(definition.IntegrationId, ct).ConfigureAwait(false);
        return integration is null
            ? new ScheduleProcedureChoice(null, null)
            : await ScheduleProcedures.FindAsync(_procedures, integration.ModuleId, definition, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// What this firing runs with: the schedule's own values, and the settings and defaults as they are now. A schedule without an
    /// integration has no settings or inputs and starts as it always did.
    /// </summary>
    private async Task<InputCheckResult> ResolveInputsAsync(
        ScheduleDefinition definition,
        ProcedureLaunchKind kind,
        string definitionId,
        ScheduleProcedureChoice choice,
        CancellationToken ct)
    {
        if (choice.Problem is not null)
            return new InputCheckResult(new Dictionary<string, object?>(), [new InputProblem("", choice.Problem)]);
        if (definition.IntegrationId is null)
            return new InputCheckResult(new Dictionary<string, object?>(), []);

        IReadOnlyDictionary<string, object?>? saved;
        try
        {
            saved = InputReading.ReadSaved(definition.InputsJson);
        }
        catch (JsonException)
        {
            // Left to throw, it would end the cycle for the schedules after this one and leave the firing claimed.
            return new InputCheckResult(new Dictionary<string, object?>(), [new InputProblem("", "The inputs saved with this schedule cannot be read.")]);
        }

        return await _inputs
            .ResolveAsync(
                new LaunchTarget(kind, definitionId, choice.Procedure?.Id),
                definition.IntegrationId.Value,
                saved,
                InputSources.Schedule,
                ct)
            .ConfigureAwait(false);
    }

    /// <summary>No run is started. The schedule stays on, so it runs at its next time once the inputs are corrected.</summary>
    private async Task BlockByInputsAsync(ScheduleFireCandidate candidate, string problems, string? resourceContextId, CancellationToken ct)
    {
        // The column holds 2048 characters, and a reason that does not fit would leave the firing claimed for ever.
        var reason = problems.Length <= MaxInputReasonLength ? problems : problems[..MaxInputReasonLength] + "…";
        await CompleteWithOutcomeAsync(candidate, "BlockedByInputs", reason, null, ct).ConfigureAwait(false);
        try
        {
            await _audit.AppendAsync(new AuditRecord(
                new AuditRecordId(Guid.NewGuid().ToString("N")),
                new ActorId("system:scheduler"),
                SchedulerAuditActionNames.BlockedByInputs,
                Resource: null,
                Outcome: "blocked",
                Timestamp: DateTimeOffset.UtcNow,
                new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                Details: $"schedule:{candidate.ScheduleId};{reason}",
                ScheduleId: candidate.ScheduleId,
                ResourceContextId: resourceContextId
            ), ct).ConfigureAwait(false);
        }
        catch (Exception ex) { LogAuditAppendFailed(ex, candidate); }
    }

    private async Task<bool> EnsureIntegrationOperationalAsync(
        IntegrationId? integrationId, string? resourceContextId, ScheduleFireCandidate candidate, CancellationToken ct)
    {
        if (integrationId is null)
        {
            try
            {
                await _audit.AppendAsync(new AuditRecord(
                    new AuditRecordId(Guid.NewGuid().ToString("N")),
                    new ActorId("system:scheduler"),
                    SchedulerAuditActionNames.LegacyScheduleWithoutIntegration,
                    Resource: null,
                    Outcome: "warning",
                    Timestamp: DateTimeOffset.UtcNow,
                    new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                    Details: $"schedule:{candidate.ScheduleId};legacy schedule has no IntegrationId; dispatch is temporarily allowed for backward compatibility.",
                    ScheduleId: candidate.ScheduleId,
                    ResourceContextId: resourceContextId
                ), ct);
            }
            catch (Exception ex)
            {
                // best-effort audit
                LogAuditAppendFailed(ex, candidate);
            }
            return true;
        }

        var integration = await _integrations.GetByIdAsync(integrationId, ct);
        if (integration is not null && integration.State == IntegrationState.Active)
            return true;

        var reason = integration is null
            ? $"Integration '{integrationId.Value}' was not found."
            : $"Integration '{integration.Id.Value}' is {integration.State}; schedule dispatch requires Active state.";
        await CompleteWithOutcomeAsync(candidate, "BlockedByLifecycle", reason, null, ct);
        try
        {
            await _audit.AppendAsync(new AuditRecord(
                new AuditRecordId(Guid.NewGuid().ToString("N")),
                new ActorId("system:scheduler"),
                SchedulerAuditActionNames.BlockedByLifecycle,
                Resource: null,
                Outcome: "blocked",
                Timestamp: DateTimeOffset.UtcNow,
                new CorrelationId(ScheduleFireCorrelation.ForAudit(candidate.ScheduleId, candidate.FireTimeUtc)),
                Details: $"schedule:{candidate.ScheduleId};{reason}",
                ScheduleId: candidate.ScheduleId,
                ResourceContextId: resourceContextId
            ), ct);
        }
        catch (Exception ex)
        {
            // best-effort audit
            LogAuditAppendFailed(ex, candidate);
        }

        return false;
    }

    private async Task CompleteWithOutcomeAsync(ScheduleFireCandidate candidate, string outcome, string? reason, string? runId, CancellationToken ct)
    {
        await _repo.CompleteRunAsync(candidate.ScheduleId, candidate.FireTimeUtc, outcome, reason, runId, ct);
        var now = DateTimeOffset.UtcNow;
        await _repo.UpdateStateAsync(candidate.AssignmentId, new ScheduleStateUpdate(
            NextDueUtc: null,
            LastAttemptedUtc: now,
            LastOutcome: outcome,
            LastOutcomeReason: reason,
            LastSuccessfulDispatchUtc: outcome == "Dispatched" ? now : null
        ), ct);
    }
}
