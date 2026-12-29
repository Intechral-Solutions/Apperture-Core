using Apperture.Persistence.SqlServer.Options;

namespace Apperture.RuntimePlane.Engine.Claims;

/// <summary>Which time limit applies to a step.</summary>
internal static class StepTimeLimits
{
    /// <summary>The integration's own value, else the module author's, else the worker's default. Never more than the worker's maximum.</summary>
    public static TimeSpan Choose(TimeSpan? ofIntegration, TimeSpan? ofModule, StepExecutionOptions options)
    {
        var limit = ofIntegration ?? ofModule ?? options.DefaultTimeLimit;
        return limit < options.MaxTimeLimit ? limit : options.MaxTimeLimit;
    }
}
