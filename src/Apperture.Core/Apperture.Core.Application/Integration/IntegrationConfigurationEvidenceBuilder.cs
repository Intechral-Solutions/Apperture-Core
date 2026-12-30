using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Connector;
using Apperture.Core.Domain.Integration;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.ModuleSdk.Integration.Readiness;
using DomainIntegration = Apperture.Core.Domain.Integration.Integration;

namespace Apperture.Core.Application.Integration;

/// <summary>Gathers persistence-backed evidence for <see cref="ConfigurationReadinessEvaluator"/>.</summary>
public sealed class IntegrationConfigurationEvidenceBuilder
{
    private readonly IIntegrationSettingsResolver _settingsResolver;
    private readonly IConnectionRepository _connectionRepository;
    private readonly IBindingEligibilityService _eligibilityService;
    private readonly IModuleRegistryService _moduleRegistry;

    public IntegrationConfigurationEvidenceBuilder(
        IIntegrationSettingsResolver settingsResolver,
        IConnectionRepository connectionRepository,
        IBindingEligibilityService eligibilityService,
        IModuleRegistryService moduleRegistry)
    {
        _settingsResolver = settingsResolver;
        _connectionRepository = connectionRepository;
        _eligibilityService = eligibilityService;
        _moduleRegistry = moduleRegistry;
    }

    public async Task<ConfigurationEvidenceSnapshot> BuildAsync(
        DomainIntegration integration,
        IntegrationConfiguration moduleConfiguration,
        IReadOnlyList<Binding> bindings,
        IReadOnlyDictionary<string, Connection?> boundConnections,
        CancellationToken cancellationToken)
    {
        var resolved = await _settingsResolver
            .ListResolvedAsync(integration.Id.Value, integration.ModuleId, cancellationToken)
            .ConfigureAwait(false);

        var settingValues = new Dictionary<string, object?>(StringComparer.Ordinal);
        var secretPresence = new Dictionary<string, SecretPresenceState>(StringComparer.Ordinal);
        var invalidSettingKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var row in resolved.Where(r => moduleConfiguration.Settings.Find(r.Key) is not null))
        {
            if (row.IsSensitive)
            {
                secretPresence[row.Key] = row.IsSecretConfigured
                    ? SecretPresenceState.Present
                    : row.Problem is not null || HasInvalidSecretReference(row)
                        ? SecretPresenceState.InvalidReference
                        : SecretPresenceState.Missing;
                if (row.Problem is not null)
                    invalidSettingKeys.Add(row.Key);
                continue;
            }

            settingValues[row.Key] = row.CurrentValue;
            if (row.Problem is not null)
                invalidSettingKeys.Add(row.Key);
        }

        var connections = new Dictionary<string, ConnectionEvidenceSnapshot>(StringComparer.Ordinal);
        var activeBySlot = bindings
            .Where(b => b.State == BindingState.Active)
            .ToLookup(b => b.SlotName, StringComparer.Ordinal);

        foreach (var requirement in moduleConfiguration.Connections)
        {
            var active = activeBySlot[requirement.Name].ToList();
            if (active.Count == 0)
            {
                connections[requirement.Name] = new ConnectionEvidenceSnapshot(IsBound: false);
                continue;
            }

            if (active.Count > 1)
            {
                connections[requirement.Name] = new ConnectionEvidenceSnapshot(
                    IsBound: true,
                    IsAvailable: false);
                continue;
            }

            var binding = active[0];
            connections[requirement.Name] = await BuildConnectionEvidenceAsync(
                    integration,
                    requirement,
                    binding,
                    boundConnections,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var modules = await _moduleRegistry.ListModulesAsync(cancellationToken).ConfigureAwait(false);
        var moduleInstalled = modules.Any(m =>
            string.Equals(m.Descriptor.ModuleId, integration.ModuleId, StringComparison.Ordinal)
            && m.Installed);

        return new ConfigurationEvidenceSnapshot(
            moduleInstalled,
            integration.State == IntegrationState.Active,
            settingValues,
            secretPresence,
            invalidSettingKeys,
            connections,
            Array.Empty<ModuleCheckFailure>());
    }

    private async Task<ConnectionEvidenceSnapshot> BuildConnectionEvidenceAsync(
        DomainIntegration integration,
        ConnectionRequirement requirement,
        Binding binding,
        IReadOnlyDictionary<string, Connection?> boundConnections,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(binding.ContractType, requirement.ContractType, StringComparison.Ordinal))
        {
            return new ConnectionEvidenceSnapshot(
                IsBound: true,
                IncompatibleType: true);
        }

        if (binding.ConnectionId is not { } connId)
        {
            return new ConnectionEvidenceSnapshot(IsBound: false);
        }

        boundConnections.TryGetValue(connId.Value, out var connection);
        if (connection is null)
        {
            return new ConnectionEvidenceSnapshot(IsBound: true, IsAvailable: false);
        }

        if (connection.State != ConnectionState.Active)
        {
            return new ConnectionEvidenceSnapshot(
                IsBound: true,
                IsDisabled: true,
                VerificationStatus: MapVerification(connection.LastVerificationStatus));
        }

        var eligible = await _eligibilityService
            .GetEligibleConnectionsAsync(
                integration.ModuleId,
                requirement.Name,
                requirement.ContractType,
                integration.ResourceContextId,
                cancellationToken)
            .ConfigureAwait(false);

        if (!eligible.Any(c => c.Id.Value == connId.Value))
        {
            return new ConnectionEvidenceSnapshot(
                IsBound: true,
                IncompatibleType: true,
                VerificationStatus: MapVerification(connection.LastVerificationStatus));
        }

        return new ConnectionEvidenceSnapshot(
            IsBound: true,
            IsAvailable: true,
            VerificationStatus: MapVerification(connection.LastVerificationStatus));
    }

    private static bool HasInvalidSecretReference(PlatformSettingResolvedValue row) =>
        row.CurrentValue is string s && !string.IsNullOrWhiteSpace(s) && !row.IsSecretConfigured;

    private static ConnectionVerificationStatusKind MapVerification(ConnectionVerificationStatus status) =>
        status switch
        {
            ConnectionVerificationStatus.Success => ConnectionVerificationStatusKind.Verified,
            ConnectionVerificationStatus.Failed => ConnectionVerificationStatusKind.InvalidCredentials,
            ConnectionVerificationStatus.Unavailable => ConnectionVerificationStatusKind.UnsupportedVerification,
            _ => ConnectionVerificationStatusKind.ConfiguredUnverified,
        };
}
