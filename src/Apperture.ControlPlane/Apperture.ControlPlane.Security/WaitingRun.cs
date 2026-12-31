using System.Text.Json;
using Apperture.Core.Domain.Workflow;
using Apperture.Persistence.SqlServer;
using Apperture.RuntimePlane.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Apperture.ControlPlane.Security;

/// <summary>
/// A run that no worker holds because it is parked or held. Only then may the control plane change the run itself; in every other state that
/// is up to the worker that claimed it.
/// </summary>
/// <remarks>
/// The start request is locked first, as a worker does. Whichever of the two comes second sees what the first one saved, so a run cannot be
/// parked or held by a worker while it is cancelled here.
/// </remarks>
internal sealed class WaitingRun
{
    private readonly AppertureDbContext _db;
    private readonly IClaimableStartRequest _request;
    private readonly OperationRunEntity _run;
    private readonly WorkflowInstanceEntity? _workflow;
    private readonly OperationInstanceEntity? _operation;

    private WaitingRun(
        AppertureDbContext db,
        IClaimableStartRequest request,
        OperationRunEntity run,
        WorkflowInstanceEntity? workflow,
        OperationInstanceEntity? operation)
    {
        _db = db;
        _request = request;
        _run = run;
        _workflow = workflow;
        _operation = operation;
    }

    public OperationRunEntity Run => _run;

    public string? CurrentStepName => _workflow is null ? _operation!.CurrentStepName : _workflow.CurrentStepName;

    /// <summary>
    /// Locks the run's start request until the current transaction ends, and returns the run when it is parked or held. Null in every other
    /// state. Call it before anything else of the run is read.
    /// </summary>
    public static async Task<WaitingRun?> LockAsync(AppertureDbContext db, string runId, CancellationToken cancellationToken)
    {
        var request = await LockRequestAsync(db, runId, cancellationToken);
        if (request is not { Status: WorkflowLifecycleStatusNames.Parked or WorkflowLifecycleStatusNames.Held })
            return null;

        var run = await db.OperationRuns.SingleAsync(x => x.Id == runId, cancellationToken);
        return request is WorkflowStartRequestEntity workflow
            ? new WaitingRun(db, request, run, await db.WorkflowInstances.SingleAsync(x => x.Id == workflow.WorkflowInstanceId, cancellationToken), null)
            : new WaitingRun(db, request, run, null, await db.OperationInstances.SingleAsync(x => x.Id == run.WorkflowInstanceId, cancellationToken));
    }

    /// <summary>
    /// Locks the run's start request until the current transaction ends, in whatever state it is. What is read of the run after this stays true
    /// until then, because a worker locks the same row before it changes the run.
    /// </summary>
    public static async Task<IClaimableStartRequest?> LockRequestAsync(AppertureDbContext db, string runId, CancellationToken cancellationToken)
    {
        var relational = db.Database.IsRelational();
        IClaimableStartRequest? request = await (relational
                ? db.WorkflowStartRequests.FromSqlInterpolated($"SELECT * FROM [WorkflowStartRequests] WITH (UPDLOCK, ROWLOCK) WHERE [RunId] = {runId}")
                : db.WorkflowStartRequests.Where(x => x.RunId == runId))
            .SingleOrDefaultAsync(cancellationToken);
        return request ?? await (relational
                ? db.OperationStartRequests.FromSqlInterpolated($"SELECT * FROM [OperationStartRequests] WITH (UPDLOCK, ROWLOCK) WHERE [RunId] = {runId}")
                : db.OperationStartRequests.Where(x => x.RunId == runId))
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>The attempts at the step that the run is held at. An operation has one step, whatever it was called at each attempt.</summary>
    public async Task<IReadOnlyList<IStepAttempt>> ReadAttemptsAsync(CancellationToken cancellationToken) =>
        _workflow is null
            ? await _db.OperationStepInstances
                .Where(x => x.OperationInstanceId == _operation!.Id).ToListAsync(cancellationToken)
            : await _db.WorkflowStepInstances
                .Where(x => x.WorkflowInstanceId == _workflow.Id && x.StepName == _workflow.CurrentStepName).ToListAsync(cancellationToken);

    /// <summary>
    /// Records an operator's decision and lets any worker take the run again. The worker reads the decision from the attempts. The run's
    /// instance stays held until then, so the worker knows what it continues.
    /// </summary>
    public void Release(string decision, string? reason, string decidedBy, DateTimeOffset now)
    {
        var done = decision == StepDecisionNames.Done;
        AddEvent(
            _workflow is null
                ? done ? OperationLifecycleEventNames.StepConfirmed : OperationLifecycleEventNames.StepRepeatChosen
                : done ? WorkflowLifecycleEventNames.StepConfirmed : WorkflowLifecycleEventNames.StepRepeatChosen,
            WorkflowLifecycleStatusNames.Requested,
            now,
            JsonSerializer.Serialize(new StepDecisionDetails(decidedBy, reason), JsonSerializerOptions.Web));
        _request.Status = WorkflowLifecycleStatusNames.Requested;
        _request.ReleaseClaim();
        _run.Status = WorkflowLifecycleStatusNames.Requested;
        _run.HoldReason = null;
    }

    /// <summary>Ends the run. No worker would ever take it to apply the cancel.</summary>
    public async Task CancelAsync(string cancelledBy, DateTimeOffset now, CancellationToken cancellationToken)
    {
        AddEvent(
            _workflow is null ? OperationLifecycleEventNames.Cancelled : WorkflowLifecycleEventNames.Cancelled,
            WorkflowLifecycleStatusNames.Cancelled,
            now,
            detailsJson: null);
        _request.Status = WorkflowLifecycleStatusNames.Cancelled;
        _request.LastError = null;
        _request.ReleaseClaim();
        _run.Status = WorkflowLifecycleStatusNames.Cancelled;
        _run.CompletedAt = now;
        _run.HoldReason = null;
        if (_workflow is null)
        {
            _operation!.Status = WorkflowLifecycleStatusNames.Cancelled;
            _operation.CurrentStepName = null;
            _operation.UpdatedAt = now;
            _operation.Version += 1;
            return;
        }

        _workflow.Status = WorkflowLifecycleStatusNames.Cancelled;
        _workflow.CurrentStepName = null;
        _workflow.UpdatedAt = now;
        _workflow.Version += 1;
        var queued = await _db.WorkflowExternalControlRequests
            .Where(x => x.RunId == _run.Id && x.Status == WorkflowExternalControlStatusNames.Queued)
            .ToListAsync(cancellationToken);
        foreach (var control in queued)
        {
            control.Status = WorkflowExternalControlStatusNames.Rejected;
            control.AppliedAt = now;
            control.AppliedBy = cancelledBy;
            control.LastError = "The run was cancelled first.";
        }
    }

    private void AddEvent(string eventType, string toStatus, DateTimeOffset now, string? detailsJson)
    {
        if (_workflow is null)
        {
            _db.OperationLifecycleEvents.Add(new OperationLifecycleEventEntity
            {
                RunId = _run.Id,
                OperationInstanceId = _operation!.Id,
                OperationDefinitionId = _run.DefinitionId,
                EventType = eventType,
                FromStatus = _run.Status,
                ToStatus = toStatus,
                OccurredAt = now,
                RelatedRunId = _run.RetryOfRunId,
                StepName = _operation.CurrentStepName,
                DetailsJson = detailsJson
            });
            return;
        }

        _db.WorkflowLifecycleEvents.Add(new WorkflowLifecycleEventEntity
        {
            RunId = _run.Id,
            WorkflowInstanceId = _workflow.Id,
            WorkflowDefinitionId = _run.DefinitionId,
            EventType = eventType,
            FromStatus = _run.Status,
            ToStatus = toStatus,
            OccurredAt = now,
            RelatedRunId = _run.RetryOfRunId,
            StepName = _workflow.CurrentStepName,
            DetailsJson = detailsJson
        });
    }
}

/// <summary>The details of the lifecycle event that records an operator's decision about a held step.</summary>
internal sealed record StepDecisionDetails(string DecidedBy, string? Reason)
{
    public static StepDecisionDetails? Read(string eventType, string? detailsJson) =>
        detailsJson is not null && eventType is WorkflowLifecycleEventNames.StepConfirmed or WorkflowLifecycleEventNames.StepRepeatChosen
            or OperationLifecycleEventNames.StepConfirmed or OperationLifecycleEventNames.StepRepeatChosen
            ? JsonSerializer.Deserialize<StepDecisionDetails>(detailsJson, JsonSerializerOptions.Web)
            : null;
}
