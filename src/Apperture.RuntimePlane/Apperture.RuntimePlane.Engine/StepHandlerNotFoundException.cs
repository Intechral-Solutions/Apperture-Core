namespace Apperture.RuntimePlane.Engine;

/// <summary>
/// Thrown when a step is about to run and no handler is registered for it on this worker. The step did not run, so the run fails:
/// it is never the same as a handler that ran and returned no result.
/// </summary>
public sealed class StepHandlerNotFoundException : InvalidOperationException
{
    /// <summary>The failure code recorded for a run that ended because a step had no handler.</summary>
    public const string FailureCode = "step_handler_missing";

    public StepHandlerNotFoundException(string moduleId, string stepName)
        : base($"Step '{stepName}' did not run because module '{moduleId}' has no handler for it on this worker.")
    {
        ModuleId = moduleId;
        StepName = stepName;
    }

    public string ModuleId { get; }

    public string StepName { get; }
}
