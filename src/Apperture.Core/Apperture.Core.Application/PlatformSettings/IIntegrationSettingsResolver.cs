namespace Apperture.Core.Application.PlatformSettings;

/// <summary>
/// The settings of one integration with their saved values or defaults: those of its module and those of Apperture itself. A
/// value saved for another module's setting stays stored and is left out.
/// </summary>
public interface IIntegrationSettingsResolver
{
    Task<IReadOnlyList<PlatformSettingResolvedValue>> ListResolvedAsync(
        string integrationId,
        string moduleId,
        CancellationToken cancellationToken = default);

    /// <summary>Null when the integration has no such setting.</summary>
    Task<PlatformSettingResolvedValue?> GetResolvedAsync(
        string integrationId,
        string moduleId,
        string key,
        CancellationToken cancellationToken = default);
}
