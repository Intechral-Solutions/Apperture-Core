namespace Apperture.RuntimePlane.Engine.Claims;

/// <summary>
/// A step's handler returned, but the database refused its outcome for a reason that trying again would not change. The run fails instead of
/// repeating the step, and the message says that the work itself was done.
/// </summary>
public sealed class StepResultNotSavedException(string stepName, Exception inner)
    : InvalidOperationException($"Step '{stepName}' finished, but its result could not be saved. Check what it did before running it again.", inner)
{
    public const string FailureCode = "step_result_not_saved";
}
