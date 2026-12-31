namespace Apperture.Core.Domain.Workflow;

/// <summary>
/// Shared workflow lifecycle vocabulary persisted in SQL and used by control plane, workers, and queries.
/// Lives in Core.Domain so persistence does not depend on RuntimePlane assemblies.
/// </summary>
public static class WorkflowLifecycleStatusNames
{
    public const string Requested = "requested";
    public const string Running = "running";
    public const string Parked = "parked";

    /// <summary>
    /// A step may have done its work, and nothing says whether it may run again. The run waits until an operator decides. No worker takes it.
    /// </summary>
    public const string Held = "held";
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";

    /// <summary>
    /// A step attempt that began and whose worker stopped or lost the run before it saved an outcome. The work may or may not have been
    /// done. Used for step attempts only, never for a run.
    /// </summary>
    public const string Interrupted = "interrupted";
}

/// <summary>
/// Durable lifecycle event names recorded for run, control-request, and step transitions.
/// </summary>
public static class WorkflowLifecycleEventNames
{
    public const string Dispatched = "workflow.dispatched";
    public const string Started = "workflow.started";
    public const string Completed = "workflow.completed";
    public const string Failed = "workflow.failed";
    public const string CancelRequested = "workflow.cancel_requested";
    public const string Cancelled = "workflow.cancelled";
    public const string ParkRequested = "workflow.park_requested";
    public const string Parked = "workflow.parked";
    public const string ResumeRequested = "workflow.resume_requested";
    public const string Resumed = "workflow.resumed";

    /// <summary>Another claim took over a run that was already running.</summary>
    public const string Recovered = "workflow.recovered";

    /// <summary>The run waits for an operator, who decides about an interrupted step.</summary>
    public const string Held = "workflow.held";

    /// <summary>An operator decided that the interrupted step runs again.</summary>
    public const string StepRepeatChosen = "workflow.step_repeat_chosen";

    /// <summary>An operator confirmed that the interrupted step did its work, so the run goes on after it.</summary>
    public const string StepConfirmed = "workflow.step_confirmed";
    public const string RetryRequested = "workflow.retry_requested";
    public const string StepStarted = "workflow.step_started";
    public const string StepCompleted = "workflow.step_completed";
    public const string StepFailed = "workflow.step_failed";
}

/// <summary>
/// Why a run is held. Persisted on <c>OperationRuns.HoldReason</c> while the run waits.
/// </summary>
public static class RunHoldReasonNames
{
    /// <summary>The step was interrupted, and its module does not say that it may run again.</summary>
    public const string Interrupted = "interrupted";

    /// <summary>The step may run again, but was interrupted too often.</summary>
    public const string InterruptedRepeatedly = "interrupted_repeatedly";

    /// <summary>The step itself reported that it cannot tell whether its work was done.</summary>
    public const string OutcomeUnknown = "outcome_unknown";
}

/// <summary>
/// What an operator decided about an interrupted step attempt.
/// </summary>
public static class StepDecisionNames
{
    /// <summary>Run the step again.</summary>
    public const string Repeat = "repeat";

    /// <summary>The step did its work. Go on after it.</summary>
    public const string Done = "done";
}

/// <summary>
/// External control request kinds the workflow runtime recipient model can accept.
/// </summary>
public static class WorkflowExternalControlKindNames
{
    public const string Park = "park";
    public const string Resume = "resume";
}

/// <summary>
/// Durable lifecycle state for queued workflow external control requests.
/// </summary>
public static class WorkflowExternalControlStatusNames
{
    public const string Queued = "queued";
    public const string Applied = "applied";
    public const string Rejected = "rejected";
}

/// <summary>
/// External control request kinds the runtime recipient model can accept.
/// </summary>
public static class RuntimeControlKindNames
{
    public const string Shutdown = "shutdown";
}

/// <summary>
/// Durable lifecycle state for queued runtime external control requests.
/// </summary>
public static class RuntimeControlStatusNames
{
    public const string Queued = "queued";
    public const string Applied = "applied";
    public const string Rejected = "rejected";
    public const string Failed = "failed";
}

/// <summary>
/// Persisted on operation runs (<c>OperationRuns.ExecutionOrigin</c>) to distinguish schedule-fired vs manual/procedure starts (Epic 64).
/// </summary>
public static class RunExecutionOriginNames
{
    public const string Schedule = "schedule";
    public const string Manual = "manual";
}
