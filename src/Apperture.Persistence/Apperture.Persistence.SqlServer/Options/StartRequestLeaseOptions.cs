namespace Apperture.Persistence.SqlServer.Options;

/// <summary>How long a worker's claim on a start request lasts, and how often it is renewed while a step runs.</summary>
public abstract class StartRequestLeaseOptions
{
    /// <summary>After this time without a renewal another worker may take the run.</summary>
    public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Time between renewals while a step runs. A step is told to stop this long before its claim can be taken, so it has time to do so.
    /// </summary>
    public TimeSpan RenewInterval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Null when the settings are usable, otherwise what is wrong with them.</summary>
    public string? FindProblem()
    {
        if (RenewInterval <= TimeSpan.Zero)
            return "RenewInterval must be longer than zero.";
        if (LeaseDuration < 3 * RenewInterval)
            return "LeaseDuration must be at least three times RenewInterval, so one missed renewal does not lose the run.";
        if (LeaseDuration > TimeSpan.FromDays(1))
            return "LeaseDuration must not be longer than one day.";
        return null;
    }
}
