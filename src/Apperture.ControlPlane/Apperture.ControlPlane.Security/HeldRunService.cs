using Apperture.Core.Application.Audit;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Workflow;
using Apperture.Persistence.SqlServer;
using Apperture.RuntimePlane.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Apperture.ControlPlane.Security;

public interface IHeldRunService
{
    /// <summary>
    /// Applies an operator's decision about the step a run is held at, and lets the run go on. Null when the run does not exist.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The caller may not control the run.</exception>
    /// <exception cref="InvalidOperationException">The run is not held, or is held at another attempt than the caller saw.</exception>
    ValueTask<HeldStepDecisionResult?> DecideAsync(OperationRunId runId, HeldStepDecision decision, CancellationToken cancellationToken = default);
}

/// <param name="StepName">The step the operator decided about.</param>
/// <param name="Attempt">The attempt the operator saw. When the run has moved on since, the decision is refused. Required: an operation's
/// first attempt is 0, so a missing number must not be read as one.</param>
/// <param name="Decision">See <see cref="StepDecisionNames"/>.</param>
/// <param name="Reason">Why. Required to confirm that the step is done, because the run then relies on the operator's word.</param>
public sealed record HeldStepDecision(string StepName, int? Attempt, string Decision, string? Reason)
{
    public const int ReasonMaxLength = 512;

    /// <summary>What is wrong with the decision itself, or null.</summary>
    public string? FindProblem() => this switch
    {
        { Decision: not (StepDecisionNames.Repeat or StepDecisionNames.Done) } =>
            $"decision must be '{StepDecisionNames.Repeat}' or '{StepDecisionNames.Done}'.",
        { StepName: null or "" } => "stepName is required.",
        { Attempt: null } => "attempt is required.",
        { Decision: StepDecisionNames.Done } when string.IsNullOrWhiteSpace(Reason) => "A reason is required to confirm that a step is done.",
        { Reason.Length: > ReasonMaxLength } => $"reason exceeds {ReasonMaxLength} characters.",
        _ => null
    };
}

public sealed record HeldStepDecisionResult(OperationRunId RunId, string StepName, string Decision);

/// <summary>
/// Decides about the interrupted step a run is held at. The decision, the released run, its lifecycle event and the audit row commit in one
/// audited unit of work. No worker takes part: the next one to take the run finds the decision.
/// </summary>
public sealed class HeldRunService : IHeldRunService
{
    private readonly AppertureDbContext _db;
    private readonly IWorkflowExternalControlAuthorizationService _workflows;
    private readonly IOperationRunCancelAuthorizationService _operations;
    private readonly IAuditedUnitOfWork _unit;

    public HeldRunService(
        AppertureDbContext db,
        IWorkflowExternalControlAuthorizationService workflows,
        IOperationRunCancelAuthorizationService operations,
        IAuditedUnitOfWork unit)
    {
        _db = db;
        _workflows = workflows;
        _operations = operations;
        _unit = unit;
    }

    public async ValueTask<HeldStepDecisionResult?> DecideAsync(
        OperationRunId runId, HeldStepDecision decision, CancellationToken cancellationToken = default)
    {
        if (decision.FindProblem() is { } problem)
            throw new ArgumentException(problem, nameof(decision));

        // The definition is fixed for a run, so permission can be decided before the unit opens.
        var known = await _db.OperationRuns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == runId.Value, cancellationToken);
        if (known is null)
            return null;

        var isWorkflow = await _db.WorkflowInstances.AsNoTracking().AnyAsync(x => x.Id == known.WorkflowInstanceId, cancellationToken);
        if (isWorkflow)
            await _workflows.EnsureCanControlRunAsync(new WorkflowDefinitionId(known.DefinitionId), cancellationToken);
        else // The same permission as to start or cancel the operation.
            await _operations.EnsureCanCancelRunAsync(new OperationId(known.DefinitionId), cancellationToken);

        var reason = string.IsNullOrWhiteSpace(decision.Reason) ? null : decision.Reason.Trim();
        return await _unit.ExecuteAsync(
            new AuditedOperation(AuditEvents.HeldStepDecidedAction(isWorkflow), AuditActor.CurrentPrincipal),
            async (transaction, ct) =>
            {
                var held = await WaitingRun.LockAsync(_db, runId.Value, ct);
                if (held is not { Run.Status: WorkflowLifecycleStatusNames.Held })
                    throw new InvalidOperationException("The run is no longer held.");

                var attempts = await held.ReadAttemptsAsync(ct);
                if (held.CurrentStepName != decision.StepName || attempts.Count == 0 || attempts.Max(x => x.Attempt) != decision.Attempt)
                    throw new InvalidOperationException("The run is held at another step or attempt now. Reload it before you decide.");

                foreach (var attempt in attempts.Where(x => x is { Status: WorkflowLifecycleStatusNames.Interrupted, Decision: null }))
                {
                    attempt.Decision = decision.Decision;
                    attempt.DecidedBy = transaction.Actor.RecordedValue;
                }

                var holdReason = held.Run.HoldReason;
                held.Release(decision.Decision, reason, transaction.Actor.RecordedValue, DateTimeOffset.UtcNow);
                await _db.SaveChangesAsync(ct);
                await transaction.StageAsync(
                    AuditEvents.HeldStepDecided(
                        isWorkflow, held.Run.Id, held.Run.WorkflowInstanceId, held.Run.DefinitionId, decision.StepName, decision.Attempt!.Value,
                        holdReason, decision.Decision, reason, held.Run.ResourceContextId),
                    ct);
                return new HeldStepDecisionResult(runId, decision.StepName, decision.Decision);
            },
            (_, _) => Task.FromResult(new HeldStepDecisionResult(runId, decision.StepName, decision.Decision)),
            cancellationToken);
    }
}
