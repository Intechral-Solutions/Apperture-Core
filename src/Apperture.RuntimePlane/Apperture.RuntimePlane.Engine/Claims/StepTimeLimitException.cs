namespace Apperture.RuntimePlane.Engine.Claims;

/// <summary>A step was told to stop because it reached its time limit, and did not finish. The run fails: a repeat would reach the limit again.</summary>
public sealed class StepTimeLimitException(string stepName, TimeSpan limit, bool stillRunning, Exception? inner)
    : TimeoutException(
        $"Step '{stepName}' reached its time limit of {Describe(limit)} and was told to stop. "
        + (stillRunning ? "It did not stop, so it may still be working. " : "It may have done some of its work. ")
        + "Check what it did before running it again.",
        inner)
{
    public const string FailureCode = "step_time_limit_reached";

    internal static string Describe(TimeSpan time)
    {
        var parts = new List<string>();
        Add((int)time.TotalHours, "hour");
        Add(time.Minutes, "minute");
        Add(time.Seconds, "second");
        return parts.Count == 0 ? "less than a second" : string.Join(" ", parts);

        void Add(int count, string unit)
        {
            if (count > 0)
                parts.Add($"{count} {unit}{(count == 1 ? "" : "s")}");
        }
    }
}
