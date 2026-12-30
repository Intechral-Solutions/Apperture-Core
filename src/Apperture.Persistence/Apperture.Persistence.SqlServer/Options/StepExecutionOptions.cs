using Apperture.Core.Application.PlatformSettings;

namespace Apperture.Persistence.SqlServer.Options;

/// <summary>How long a step may run, and how a running step is told to stop.</summary>
public sealed class StepExecutionOptions
{
    public const string SectionName = "StepExecution";

    /// <summary>For a step whose module and integration set no time limit.</summary>
    public TimeSpan DefaultTimeLimit { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>No step on this worker gets longer than this, whatever its module or integration says.</summary>
    public TimeSpan MaxTimeLimit { get; init; } = TimeSpan.FromHours(24);

    /// <summary>How long a step has to stop after it was told to. After that the worker goes on without it.</summary>
    public TimeSpan StopGrace { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long a stopping worker lets the current step go on before it tells the step to stop.</summary>
    public TimeSpan ShutdownWait { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Time between looks for a cancel request while a step runs.</summary>
    public TimeSpan CancelCheckInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The longest a stopping worker needs: the wait, the grace, and time to save the outcome.</summary>
    public TimeSpan ShutdownTime => ShutdownWait + StopGrace + TimeSpan.FromSeconds(30);

    /// <summary>Null when the settings are usable, otherwise what is wrong with them.</summary>
    public string? FindProblem()
    {
        if (DefaultTimeLimit <= TimeSpan.Zero || MaxTimeLimit < DefaultTimeLimit)
            return "DefaultTimeLimit must be longer than zero, and not longer than MaxTimeLimit.";
        if (MaxTimeLimit > StepTimeLimitSettings.Longest)
            return "MaxTimeLimit must not be longer than seven days.";
        if (StopGrace <= TimeSpan.Zero || StopGrace > TimeSpan.FromMinutes(10))
            return "StopGrace must be longer than zero, and at most ten minutes.";
        if (ShutdownWait < TimeSpan.Zero || ShutdownWait > TimeSpan.FromHours(1))
            return "ShutdownWait must not be negative, and at most one hour.";
        if (CancelCheckInterval <= TimeSpan.Zero || CancelCheckInterval > TimeSpan.FromMinutes(1))
            return "CancelCheckInterval must be longer than zero, and at most one minute.";
        return null;
    }
}
