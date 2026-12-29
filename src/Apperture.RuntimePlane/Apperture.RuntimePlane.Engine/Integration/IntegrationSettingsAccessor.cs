using Apperture.Core.Application.Execution;
using Apperture.Core.Application.Integration;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.RuntimePlane.Engine.Integration;

/// <inheritdoc />
public sealed class IntegrationSettingsAccessor : IIntegrationSettingsAccessor
{
    private readonly IIntegrationExecutionScopeAccessor _scope;
    private readonly IIntegrationConfigurationRegistry _configurations;
    private readonly IIntegrationSettingsResolver _settingsResolver;
    private readonly ISettingSecretResolver _settingSecrets;

    public IntegrationSettingsAccessor(
        IIntegrationExecutionScopeAccessor scope,
        IIntegrationConfigurationRegistry configurations,
        IIntegrationSettingsResolver settingsResolver,
        ISettingSecretResolver settingSecrets)
    {
        _scope = scope;
        _configurations = configurations;
        _settingsResolver = settingsResolver;
        _settingSecrets = settingSecrets;
    }

    /// <inheritdoc />
    public async ValueTask<T> ReadAsync<T>(CancellationToken cancellationToken = default)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(_scope.ModuleId))
            throw new InvalidOperationException("Settings can only be read while a step runs.");
        var moduleId = _scope.ModuleId;
        if (!_configurations.TryGetModuleConfiguration(moduleId, out var configuration))
            throw new InvalidOperationException($"Module '{moduleId}' does not describe any settings.");

        // A run without an integration has nothing saved, so it gets the defaults.
        var saved = string.IsNullOrWhiteSpace(_scope.IntegrationId)
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : await ReadSavedAsync(_scope.IntegrationId, moduleId, cancellationToken).ConfigureAwait(false);
        return IntegrationSettingsReader.Read<T>(configuration.Settings, saved);
    }

    private async Task<Dictionary<string, object?>> ReadSavedAsync(string integrationId, string moduleId, CancellationToken cancellationToken)
    {
        var rows = await _settingsResolver.ListResolvedAsync(integrationId, moduleId, cancellationToken).ConfigureAwait(false);
        var saved = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var row in rows.Where(r => r.HasPlatformOverride))
        {
            if (row.Problem is not null)
                saved[row.Key] = new UnusableSetting(row.Problem);
            else if (!row.IsSensitive)
                saved[row.Key] = row.CurrentValue;
            else if (row.IsSecretConfigured && row.CurrentValue is string secretRef)
                saved[row.Key] = new SecretInput(ct => ReadSecretAsync(integrationId, row.Key, secretRef, ct));
        }

        return saved;
    }

    private async ValueTask<string> ReadSecretAsync(string integrationId, string key, string secretRef, CancellationToken cancellationToken)
    {
        try
        {
            // The row's reference is not proof of anything: the boundary resolves it only if the secret's own descriptor says this
            // integration's setting owns it. Text that is not a reference at all is refused there too, with the same evidence row.
            var plaintext = await _settingSecrets
                .ResolveIntegrationSettingAsync(integrationId, key, secretRef, SettingSecretResolutionPath.Run, cancellationToken)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(plaintext))
                throw IntegrationConfigurationException.InvalidSecretReference(key);
            return plaintext;
        }
        catch (IntegrationConfigurationException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SettingSecretUnavailableException)
        {
            // Another holder's secret, a missing or disabled one, or unreadable text: to the module the secret is not configured.
            throw IntegrationConfigurationException.MissingSecret(key);
        }
        catch (Exception)
        {
            throw IntegrationConfigurationException.InvalidSecretReference(key);
        }
    }
}
