namespace Apperture.RuntimePlane.Abstractions;

/// <summary>
/// Durable lifecycle event names for operation executions.
/// </summary>
public static class OperationLifecycleEventNames
{
    public const string Dispatched = "operation.dispatched";
    public const string Started = "operation.started";
    public const string Completed = "operation.completed";
    public const string Failed = "operation.failed";

    /// <summary>Another claim took over a run that was already running.</summary>
    public const string Recovered = "operation.recovered";

    /// <summary>The run waits for an operator, who decides about the interrupted step.</summary>
    public const string Held = "operation.held";

    /// <summary>A held run goes on after an operator decided.</summary>
    public const string Resumed = "operation.resumed";

    /// <summary>An operator decided that the interrupted step runs again.</summary>
    public const string StepRepeatChosen = "operation.step_repeat_chosen";

    /// <summary>An operator confirmed that the interrupted step did its work, so the run is complete.</summary>
    public const string StepConfirmed = "operation.step_confirmed";

    public const string CancelRequested = "operation.cancel_requested";
    public const string Cancelled = "operation.cancelled";
}

