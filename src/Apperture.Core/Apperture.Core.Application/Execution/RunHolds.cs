using Apperture.Core.Domain.Workflow;

namespace Apperture.Core.Application.Execution;

/// <summary>Tells an operator why a run is held.</summary>
public static class RunHolds
{
    public static string Describe(string? reason, string stepName) => reason switch
    {
        RunHoldReasonNames.OutcomeUnknown =>
            $"Step '{stepName}' could not tell whether its work was done. Check what it did, then choose how the run goes on.",
        RunHoldReasonNames.InterruptedRepeatedly =>
            $"Step '{stepName}' was interrupted several times, so it is not started again by itself. Find out what interrupts it, then choose how the run goes on.",
        _ =>
            $"Step '{stepName}' was interrupted, and it may have done some or all of its work. Check what it did, then choose how the run goes on."
    };
}
