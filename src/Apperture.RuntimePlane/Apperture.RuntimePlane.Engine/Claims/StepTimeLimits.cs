using Apperture.Core.Application.PlatformSettings;
using Apperture.Persistence.SqlServer.Options;
using Microsoft.Extensions.Logging;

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

    /// <summary>The limit an operator set for the integration, or null. A saved limit that cannot be used is logged and counts as not set.</summary>
    public static async Task<TimeSpan?> OfIntegrationAsync(
        IIntegrationSettingsResolver? settings,
        string? integrationId,
        string moduleId,
        string key,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        if (settings is null || string.IsNullOrWhiteSpace(integrationId))
            return null;

        var saved = await settings.GetResolvedAsync(integrationId, moduleId, key, cancellationToken);
        if (saved is not { HasPlatformOverride: true })
            return null;
        if (saved is { Problem: null, CurrentValue: TimeSpan limit })
            return limit;

        logger?.LogWarning(
            "The time limit {SettingKey} saved for integration {IntegrationId} cannot be used, so the module's or the worker's own limit applies. {Problem}",
            key, integrationId, saved.Problem);
        return null;
    }
}
