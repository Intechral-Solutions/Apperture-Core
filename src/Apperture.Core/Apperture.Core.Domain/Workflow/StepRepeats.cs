namespace Apperture.Core.Domain.Workflow;

/// <summary>How often a step that is safe to repeat runs again by itself after interruptions. Then its run is held for an operator.</summary>
public static class StepRepeats
{
    /// <summary>For a step whose module sets no number.</summary>
    public const int Default = 3;

    /// <summary>The most a module can set. A step that is interrupted this often has a problem that repeating does not solve.</summary>
    public const int Max = 10;
}
