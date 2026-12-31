using System.Text.Json;
using Apperture.Core.Application;
using Apperture.Core.Application.ControlFacade;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Audit;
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
/// Processes persisted workflow start requests (claim + execute + lifecycle updates).
/// Intended for instance-plane worker hosts. Definition resolution at process boundaries is lifecycle-governed (Epic 27 — Epic27-Execution-Surface-Inventory.md).
/// </summary>
public sealed class WorkflowStartRequestProcessor
{
    private const string SupportingFailureMessage = "Execution failed. See failure summary for operator-safe diagnostics.";

    private readonly AppertureDbContext _db;
    private readonly IWorkflowExecutor _executor;
    private readonly IWorkflowDefinitionResolver _definitionResolver;
    private readonly IModuleRegistryService? _moduleRegistry;
    private readonly IAuditService? _audit;
    private readonly ILogger? _logger;
    private readonly string _workerId;
    private readonly StepExecutionOptions _steps;
    private readonly IIntegrationSettingsResolver? _settings;
    private readonly StartClaims<WorkflowStartRequestEntity> _claims;
    private readonly IntegrationExecutionOptions? _integrationExecution;
    private readonly ExecutionLifecyclePlatformEventEmitter? _lifecycleEmitter;
    private readonly IProcedureRegistryService? _procedures;

    public WorkflowStartRequestProcessor(
        AppertureDbContext db,
        IWorkflowExecutor executor,
        IWorkflowDefinitionResolver definitionResolver,
        string workerId,
        IOptions<WorkflowStartRequestLeaseOptions> leaseOptions,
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
        _definitionResolver = definitionResolver;
        _workerId = workerId;
        _steps = stepExecution?.Value ?? new StepExecutionOptions();
        _settings = settings;
        _claims = new StartClaims<WorkflowStartRequestEntity>(db, StartClaimSql.WorkflowTable, workerId, leaseOptions.Value, _steps, logger);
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
    /// Runs a claimed workflow to its end, to a park or until the claim is lost. Each change is saved on its own: a run shows its progress while
    /// it runs, and after an interruption the next claim continues at the step that was interrupted.
    /// </summary>
    /// <remarks>
    /// When the worker stops during a step, or the database stays unreachable, the run is left as it is and this throws. The claim then runs
    /// out and another claim takes the run over. Such a step is recorded as interrupted, never as failed.
    /// </remarks>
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

        WorkflowDefinition definition;
        IReadOnlyDictionary<string, object?> parameters;
        int startIndex;
        try
        {
            // Lifecycle gate: resolution here distinguishes new start from continuation (Epic 27 CP).
            // New run, resume, and stale reclaim all re-enter here; definition must be executable.
            // Within this invocation, steps execute without re-resolution until terminal/park/lease loss.
            definition = await ResolveDefinitionOrThrowAsync(rows.Request.WorkflowDefinitionId, cancellationToken);
            var inputs = await LaunchInputs.ForWorkflowAsync(_procedures, rows.Request.WorkflowDefinitionId, rows.Request.ProcedureId, cancellationToken);
            parameters = MergeWorkflowStepParameters(
                InputReading.ReadAcceptedRequest(rows.Request.ParametersJson, inputs), rows.Run.Id, rows.Instance.Id);
            startIndex = string.IsNullOrWhiteSpace(rows.Instance.CurrentStepName)
                ? 0
                : FindStepIndex(definition.StepNames, rows.Instance.CurrentStepName);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            await FailAsync(claim, ex, step: null, events: null, cancellationToken);
            return;
        }

        if (startIndex >= definition.StepNames.Count)
        {
            await FinishWithoutResultAsync(claim, definition, cancellationToken);
            return;
        }

        for (var stepIndex = startIndex; stepIndex < definition.StepNames.Count; stepIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stepName = definition.StepNames[stepIndex];
            // Read for each step, so that a changed limit counts from the next step on.
            var ofIntegration = await StepTimeLimits.OfIntegrationAsync(
                _settings,
                IntegrationOf(rows.Request, rows.Instance),
                definition.ModuleId,
                StepTimeLimitSettings.KeyOfStep(definition.Id.Value, stepName),
                _logger,
                cancellationToken);
            var repeats = definition.StepsSafeToRepeat.Contains(stepName, StringComparer.Ordinal)
                ? definition.StepRepeatLimits.GetValueOrDefault(stepName, StepRepeats.Default)
                : 0;
            var begin = await _claims.SaveAsync(claim, (request, token) => StartStepAsync(request, stepName, repeats, token), cancellationToken);
            if (!begin.Held)
                return;
            if (begin.Value.Skipped)
            {
                if (stepIndex + 1 == definition.StepNames.Count)
                    await FinishWithoutResultAsync(claim, definition, cancellationToken);
                continue;
            }

            if (begin.Value.Held is { } held)
                await AnnounceHeldAsync(held, definition.ModuleId);
            if (begin.Value.Started is not { } step)
                return;

            var limit = StepTimeLimits.Choose(
                ofIntegration,
                definition.StepTimeLimits.TryGetValue(stepName, out var ofModule) ? ofModule : null,
                _steps);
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
            var nextStep = stepIndex + 1 < definition.StepNames.Count ? definition.StepNames[stepIndex + 1] : null;
            ClaimedSave<WorkflowRows?> saved;
            try
            {
                saved = await _claims.SaveOutcomeAsync(
                    claim, (request, token) => CompleteStepAsync(request, step, nextStep, run, token), cancellationToken);
            }
            // Out of retries means that the database could not be reached, so nothing is known to be wrong with the result.
            catch (Exception ex) when (ex is not RetryLimitExceededException)
            {
                await FailAsync(claim, new StepResultNotSavedException(stepName, ex), step, events: null, cancellationToken);
                return;
            }

            if (!saved.Held)
                return;
            if (nextStep is null && saved.Value is { } done)
                await AnnounceCompletedAsync(done, definition, run.Result);
        }
    }

    private sealed record WorkflowRows(WorkflowStartRequestEntity Request, WorkflowInstanceEntity Instance, OperationRunEntity Run);

    private sealed record StartedStep(WorkflowRows Rows, string Name, int Attempt);

    private sealed record HeldStep(WorkflowRows Rows, string Name, int Attempt, string Reason);

    /// <summary>What happened when a step was about to begin. All empty when the run stops here.</summary>
    private sealed record StepBegin(StartedStep? Started = null, HeldStep? Held = null, bool Skipped = false);

    private async Task<WorkflowRows> LoadAsync(WorkflowStartRequestEntity request, CancellationToken cancellationToken) =>
        new(request,
            await _db.WorkflowInstances.SingleAsync(x => x.Id == request.WorkflowInstanceId, cancellationToken),
            await _db.OperationRuns.SingleAsync(x => x.Id == request.RunId, cancellationToken));

    /// <summary>Moves a claimed run into running: a new start, a resume, or the recovery of a run whose worker is gone. Null when there is nothing to run.</summary>
    private async Task<WorkflowRows?> BeginAsync(WorkflowStartRequestEntity request, CancellationToken cancellationToken)
    {
        var instance = await _db.WorkflowInstances.FirstOrDefaultAsync(x => x.Id == request.WorkflowInstanceId, cancellationToken);
        var run = await _db.OperationRuns.FirstOrDefaultAsync(x => x.Id == request.RunId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        if (instance is null || run is null)
        {
            request.Status = WorkflowLifecycleStatusNames.Failed;
            request.LastError = "Missing WorkflowInstance or OperationRun record for start request.";
            request.ReleaseClaim();
            if (run is not null)
            {
                run.Status = WorkflowLifecycleStatusNames.Failed;
                run.CompletedAt = now;
            }

            return null;
        }

        var rows = new WorkflowRows(request, instance, run);
        if (string.Equals(instance.Status, WorkflowLifecycleStatusNames.Parked, StringComparison.Ordinal))
        {
            var resume = await GetQueuedControlRequestAsync(request.RunId, WorkflowExternalControlKindNames.Resume, cancellationToken);
            if (resume is null)
            {
                request.Status = WorkflowLifecycleStatusNames.Parked;
                request.ReleaseClaim();
                return null;
            }

            MarkControlApplied(resume, now);
            instance.Version += 1;
            request.LastError = null;
            AddEvent(rows, WorkflowLifecycleEventNames.Resumed, WorkflowLifecycleStatusNames.Parked, WorkflowLifecycleStatusNames.Running, instance.CurrentStepName, now);
        }
        else if (string.Equals(instance.Status, WorkflowLifecycleStatusNames.Running, StringComparison.Ordinal))
        {
            var open = await _db.WorkflowStepInstances
                .Where(x => x.WorkflowInstanceId == instance.Id && x.Status == WorkflowLifecycleStatusNames.Running)
                .ToListAsync(cancellationToken);
            foreach (var step in open)
            {
                step.Status = WorkflowLifecycleStatusNames.Interrupted;
                step.EndedAt = now;
                step.Error = InterruptedRuns.StepMessage;
            }

            await InterruptedRuns.CloseItemGroupsAsync(_db, run.Id, now, cancellationToken);
            instance.Version += 1;
            AddEvent(rows, WorkflowLifecycleEventNames.Recovered, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Running, instance.CurrentStepName, now);
        }
        else if (string.Equals(instance.Status, WorkflowLifecycleStatusNames.Held, StringComparison.Ordinal))
        {
            instance.Version += 1;
            AddEvent(rows, WorkflowLifecycleEventNames.Resumed, WorkflowLifecycleStatusNames.Held, WorkflowLifecycleStatusNames.Running, instance.CurrentStepName, now);
        }
        else
        {
            AddEvent(rows, WorkflowLifecycleEventNames.Started, WorkflowLifecycleStatusNames.Requested, WorkflowLifecycleStatusNames.Running, null, now);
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
    /// Records that a step begins, or that it does not: a cancel or park was asked for first, an operator must decide about an interrupted
    /// attempt, or an operator confirmed that the step is done.
    /// </summary>
    private async Task<StepBegin> StartStepAsync(
        WorkflowStartRequestEntity request, string stepName, int repeats, CancellationToken cancellationToken)
    {
        var rows = await LoadAsync(request, cancellationToken);
        if (await IsCancelRequestedAsync(request.RunId, cancellationToken))
        {
            ApplyCancelled(rows, stepName);
            return new StepBegin();
        }

        var attempts = await _db.WorkflowStepInstances
            .Where(x => x.WorkflowInstanceId == rows.Instance.Id && x.StepName == stepName)
            .ToListAsync(cancellationToken);
        var latest = attempts.Count == 0 ? 0 : attempts.Max(x => x.Attempt);
        switch (InterruptedRuns.Decide(attempts, repeats))
        {
            case StepStart.Skip:
                return new StepBegin(Skipped: true);
            case StepStart.Hold:
                var reason = repeats > 0 ? RunHoldReasonNames.InterruptedRepeatedly : RunHoldReasonNames.Interrupted;
                return new StepBegin(Held: await ApplyHeldAsync(rows, stepName, latest, reason, cancellationToken));
        }

        if (await TryApplyParkAsync(rows, stepName, cancellationToken))
            return new StepBegin();

        var now = DateTimeOffset.UtcNow;
        var attempt = latest + 1;
        rows.Instance.CurrentStepName = stepName;
        rows.Instance.Version += 1;
        rows.Instance.UpdatedAt = now;
        _db.WorkflowStepInstances.Add(new WorkflowStepInstanceEntity
        {
            WorkflowInstanceId = rows.Instance.Id,
            StepName = stepName,
            Attempt = attempt,
            Status = WorkflowLifecycleStatusNames.Running,
            StartedAt = now
        });
        return new StepBegin(new StartedStep(rows, stepName, attempt));
    }

    private string? IntegrationOf(WorkflowStartRequestEntity request, WorkflowInstanceEntity instance) =>
        request.IntegrationId ?? instance.IntegrationId ?? _integrationExecution?.DefaultIntegrationId;

    private Task<StepRun> RunStepAsync(
        StartClaim claim,
        WorkflowDefinition definition,
        StartedStep step,
        TimeSpan limit,
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken stopping)
    {
        var (request, instance, run) = step.Rows;

        // Execute step; a handler may return null. A step without a handler throws and fails the run.
        var domainInstance = new WorkflowInstance(
            new WorkflowInstanceId(instance.Id),
            new WorkflowDefinitionId(instance.DefinitionId),
            instance.Status,
            instance.CreatedAt,
            instance.UpdatedAt,
            instance.CorrelationKey,
            instance.CurrentStepName,
            instance.Version);
        var integrationScope = IntegrationOf(request, instance);
        string? scheduleId = ControlFacade.TryParseScheduleId(instance.CorrelationKey, out var parsed) ? parsed : null;
        return _claims.RunStepAsync(
            claim,
            step.Name,
            limit,
            (db, token) => db.WorkflowCancelRequests.AnyAsync(x => x.RunId == claim.RunId, token),
            (events, token) => _executor.ExecuteStepAsync(
                definition,
                step.Name,
                domainInstance,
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
                    Attempt = step.Attempt,
                    ReadData = (stepName, reading) => _claims.ReadAsync(
                        (db, read) => db.WorkflowStepInstances
                            .Where(x => x.WorkflowInstanceId == instance.Id && x.StepName == stepName && x.Status == WorkflowLifecycleStatusNames.Completed)
                            .OrderByDescending(x => x.Attempt)
                            .Select(x => x.SavedDataJson)
                            .FirstOrDefaultAsync(read),
                        reading)
                },
                token),
            stopping);
    }

    /// <summary>
    /// Saves a step's outcome and events together with what comes next: the following step, or the end of the run. Returns the rows of a run
    /// that completed, otherwise null.
    /// </summary>
    private async Task<WorkflowRows?> CompleteStepAsync(
        WorkflowStartRequestEntity request, StartedStep step, string? nextStep, StepRun run, CancellationToken cancellationToken)
    {
        var rows = await LoadAsync(request, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var stepRow = await FindStepAsync(step, cancellationToken);
        stepRow.Status = WorkflowLifecycleStatusNames.Completed;
        stepRow.EndedAt = now;
        stepRow.Error = null;
        stepRow.SavedDataJson = run.Events.Data;
        var capture = RunOutputCapture.TryCapture(run.Result);
        stepRow.ResultSummary = capture.CapturedOutputSummary;
        await StepEvents.AddAsync(_db, run.Events.All, cancellationToken);

        if (nextStep is null)
            return await FinishAsync(rows, capture, cancellationToken);

        rows.Instance.CurrentStepName = nextStep;
        rows.Instance.Version += 1;
        rows.Instance.UpdatedAt = now;
        return null;
    }

    /// <summary>Ends a run that has no step left to run, and so no result to show.</summary>
    private async Task FinishWithoutResultAsync(StartClaim claim, WorkflowDefinition definition, CancellationToken cancellationToken)
    {
        var finished = await _claims.SaveAsync(
            claim,
            async (request, token) => await FinishAsync(await LoadAsync(request, token), RunOutputCapture.TryCapture(null), token),
            cancellationToken);
        if (finished is { Held: true, Value: { } completed })
            await AnnounceCompletedAsync(completed, definition, null);
    }

    /// <summary>Ends a run whose steps are all done. Null when a cancel arrived first: cancelled is preferred over completed.</summary>
    private async Task<WorkflowRows?> FinishAsync(WorkflowRows rows, RunOutputCaptureResult capture, CancellationToken cancellationToken)
    {
        var (request, instance, run) = rows;
        if (await IsCancelRequestedAsync(request.RunId, cancellationToken))
        {
            ApplyCancelled(rows, null);
            return null;
        }

        var now = DateTimeOffset.UtcNow;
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

        await RejectQueuedParkRequestAsync(request.RunId, "Run completed before park control could be applied.", cancellationToken);
        AddEvent(rows, WorkflowLifecycleEventNames.Completed, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Completed, null, now);
        return rows;
    }

    private async Task AnnounceCompletedAsync(WorkflowRows rows, WorkflowDefinition definition, object? result)
    {
        LogExecutionContractSignalForSuccess(rows.Run.Id, result);
        await TryEmitExecutionLifecycleAsync(
            WorkflowLifecycleStatusNames.Completed,
            rows.Run,
            definition.Id.Value,
            definition.ModuleId,
            rows.Request,
            rows.Instance,
            definition.StepNames.Count,
            failedStepName: null,
            failureException: null,
            CancellationToken.None);
    }

    private async Task FailAsync(StartClaim claim, Exception ex, StartedStep? step, StepEventBuffer? events, CancellationToken stopping)
    {
        _logger?.LogError(ex, "Start request execution failed. RunId={RunId}", claim.RunId);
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
                AddEvent(rows, WorkflowLifecycleEventNames.Failed, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Failed, step?.Name, now, failure.FailureDiagnosticsJson);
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
            stepCount: null,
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

                return await ApplyHeldAsync(rows, step.Name, step.Attempt, RunHoldReasonNames.OutcomeUnknown, token);
            },
            stopping);
        if (saved is { Held: true, Value: { } held })
            await AnnounceHeldAsync(held, moduleId);
    }

    private async Task<HeldStep> ApplyHeldAsync(WorkflowRows rows, string stepName, int attempt, string reason, CancellationToken cancellationToken)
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
        await RejectQueuedParkRequestAsync(run.Id, InterruptedRuns.ParkRejectedMessage, cancellationToken);
        AddEvent(
            rows, WorkflowLifecycleEventNames.Held, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Held, stepName, now,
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
                ExecutionKind: "workflow",
                DefinitionId: instance.DefinitionId,
                StepName: held.Name,
                Attempt: held.Attempt,
                HoldReason: held.Reason,
                HeldAtUtc: DateTimeOffset.UtcNow,
                IntegrationId: request.IntegrationId ?? instance.IntegrationId ?? run.IntegrationId,
                ModuleId: moduleId,
                ProcedureId: request.ProcedureId,
                ScheduleId: ControlFacade.TryParseScheduleId(instance.CorrelationKey, out var scheduleId) ? scheduleId : null,
                CorrelationId: request.CorrelationId,
                CausationId: PlatformEventScopeCorrelation.CausationFromRunId(run.Id),
                ResourceContextId: run.ResourceContextId),
            CancellationToken.None);
    }

    private Task<WorkflowStepInstanceEntity> FindStepAsync(StartedStep step, CancellationToken cancellationToken)
    {
        var instanceId = step.Rows.Instance.Id;
        return _db.WorkflowStepInstances.SingleAsync(
            x => x.WorkflowInstanceId == instanceId && x.StepName == step.Name && x.Attempt == step.Attempt, cancellationToken);
    }

    private void AddEvent(
        WorkflowRows rows, string eventType, string fromStatus, string toStatus, string? stepName, DateTimeOffset occurredAt, string? detailsJson = null) =>
        _db.WorkflowLifecycleEvents.Add(new WorkflowLifecycleEventEntity
        {
            RunId = rows.Run.Id,
            WorkflowInstanceId = rows.Instance.Id,
            WorkflowDefinitionId = rows.Instance.DefinitionId,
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
        WorkflowStartRequestEntity request,
        WorkflowInstanceEntity instance,
        int? stepCount,
        string? failedStepName,
        Exception? failureException,
        CancellationToken cancellationToken)
    {
        if (_lifecycleEmitter is null)
            return;

        string? scheduleId = null;
        if (ControlFacade.TryParseScheduleId(instance.CorrelationKey, out var parsedSchedule))
            scheduleId = parsedSchedule;

        var integrationId = request.IntegrationId ?? instance.IntegrationId ?? run.IntegrationId;

        await _lifecycleEmitter.TryEmitTerminalAsync(
            new ExecutionLifecycleTerminalContext(
                RunId: run.Id,
                TerminalStatus: terminalStatus,
                ExecutionKind: "workflow",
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
                StepCount: stepCount,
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

    private async ValueTask<bool> IsCancelRequestedAsync(string runId, CancellationToken cancellationToken)
    {
        return await _db.WorkflowCancelRequests.AsNoTracking()
            .AnyAsync(x => x.RunId == runId, cancellationToken);
    }

    private async ValueTask<WorkflowExternalControlRequestEntity?> GetQueuedControlRequestAsync(
        string runId,
        string controlKind,
        CancellationToken cancellationToken)
    {
        return await _db.WorkflowExternalControlRequests
            .FirstOrDefaultAsync(x =>
                x.RunId == runId &&
                x.ControlKind == controlKind &&
                x.Status == WorkflowExternalControlStatusNames.Queued,
                cancellationToken);
    }

    private static int FindStepIndex(IReadOnlyList<string> stepNames, string currentStepName)
    {
        for (var i = 0; i < stepNames.Count; i++)
        {
            if (string.Equals(stepNames[i], currentStepName, StringComparison.Ordinal))
                return i;
        }

        throw new InvalidOperationException($"Workflow step '{currentStepName}' could not be recovered for resume.");
    }

    private void MarkControlApplied(WorkflowExternalControlRequestEntity controlRequest, DateTimeOffset appliedAt)
    {
        controlRequest.Status = WorkflowExternalControlStatusNames.Applied;
        controlRequest.AppliedAt = appliedAt;
        controlRequest.AppliedBy = _workerId;
        controlRequest.LastError = null;
    }

    private async ValueTask<bool> TryApplyParkAsync(WorkflowRows rows, string stepName, CancellationToken cancellationToken)
    {
        var (request, instance, run) = rows;
        var parkRequest = await GetQueuedControlRequestAsync(request.RunId, WorkflowExternalControlKindNames.Park, cancellationToken);
        if (parkRequest is null)
            return false;

        var now = DateTimeOffset.UtcNow;
        MarkControlApplied(parkRequest, now);
        request.Status = WorkflowLifecycleStatusNames.Parked;
        request.LastError = null;
        request.ReleaseClaim();
        instance.Status = WorkflowLifecycleStatusNames.Parked;
        instance.CurrentStepName = stepName;
        instance.Version += 1;
        instance.UpdatedAt = now;
        run.Status = WorkflowLifecycleStatusNames.Parked;
        run.CompletedAt = null;
        AddEvent(rows, WorkflowLifecycleEventNames.Parked, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Parked, stepName, now);
        return true;
    }

    private async ValueTask RejectQueuedParkRequestAsync(string runId, string reason, CancellationToken cancellationToken)
    {
        var parkRequest = await GetQueuedControlRequestAsync(runId, WorkflowExternalControlKindNames.Park, cancellationToken);
        if (parkRequest is null)
            return;

        parkRequest.Status = WorkflowExternalControlStatusNames.Rejected;
        parkRequest.AppliedAt = DateTimeOffset.UtcNow;
        parkRequest.AppliedBy = _workerId;
        parkRequest.LastError = reason;
    }

    private void ApplyCancelled(WorkflowRows rows, string? stepName)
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
        AddEvent(rows, WorkflowLifecycleEventNames.Cancelled, WorkflowLifecycleStatusNames.Running, WorkflowLifecycleStatusNames.Cancelled, stepName, now);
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
                    LifecycleExecutionAuditActionNames.WorkflowRunDefinitionUnavailable,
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

    private async ValueTask<WorkflowDefinition> ResolveDefinitionOrThrowAsync(string workflowDefinitionId, CancellationToken cancellationToken)
    {
        var id = new WorkflowDefinitionId(workflowDefinitionId);
        var definition = await _definitionResolver.GetByIdAsync(id, cancellationToken);
        if (definition is not null)
            return definition;

        if (_moduleRegistry is not null)
        {
            var catalog = await _moduleRegistry.ListModulesAsync(cancellationToken).ConfigureAwait(false);
            foreach (var entry in catalog)
            {
                var hasWorkflow = entry.Descriptor.Contributions.OfType<WorkflowContributionDescriptor>()
                    .Any(w => string.Equals(w.Id, workflowDefinitionId, StringComparison.Ordinal));
                if (hasWorkflow && !entry.EffectivelyActive)
                {
                    throw new DefinitionNotExecutableException(
                        workflowDefinitionId,
                        ExecutionDefinitionKind.Workflow,
                        "Workflow definition is not effectively active for execution (module disabled, invalid, or blocked).");
                }
            }
        }

        throw new DefinitionNotExecutableException(
            workflowDefinitionId,
            ExecutionDefinitionKind.Workflow,
            $"Unknown workflow definition id '{workflowDefinitionId}'.");
    }

    /// <summary>
    /// Merges user workflow parameters with stable execution keys for step handlers (run / instance correlation).
    /// System keys overwrite user-supplied values with the same name to prevent spoofing.
    /// </summary>
    private static IReadOnlyDictionary<string, object?> MergeWorkflowStepParameters(
        IReadOnlyDictionary<string, object?>? userParams,
        string runId,
        string workflowInstanceId)
    {
        var d = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (userParams is not null)
        {
            foreach (var kv in userParams)
                d[kv.Key] = kv.Value;
        }

        d["__appertureRunId"] = runId;
        d["__appertureWorkflowInstanceId"] = workflowInstanceId;
        return d;
    }
}
