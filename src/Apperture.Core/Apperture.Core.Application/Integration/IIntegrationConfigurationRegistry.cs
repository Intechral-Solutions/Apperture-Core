using Apperture.ModuleSdk.Integration.Configuration;

namespace Apperture.Core.Application.Integration;

/// <summary>What the integrations of each module are configured with. Modules that declare nothing are absent.</summary>
public interface IIntegrationConfigurationRegistry
{
    IReadOnlyList<string> GetRegisteredModuleIds();

    bool TryGetModuleConfiguration(string moduleId, out IntegrationConfiguration configuration);
}

/// <summary>DI binding of a module id to what its integrations are configured with.</summary>
public sealed record ModuleIntegrationConfigurationBinding(string ModuleId, IntegrationConfiguration Configuration);
