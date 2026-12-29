using Apperture.ModuleSdk.Integration.Configuration;

namespace Apperture.Core.Application.Integration;

/// <inheritdoc />
public sealed class IntegrationConfigurationRegistry : IIntegrationConfigurationRegistry
{
    private readonly Dictionary<string, IntegrationConfiguration> _byModule = new(StringComparer.Ordinal);

    public IntegrationConfigurationRegistry(IEnumerable<ModuleIntegrationConfigurationBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        foreach (var binding in bindings)
        {
            // Hosts have already refused a faulty module by name (IntegrationConfigurationValidator). This covers any other caller.
            if (binding.Configuration.Faults.Count > 0)
                throw new InvalidOperationException($"The settings or connections of module '{binding.ModuleId}' are faulty. {string.Join(" ", binding.Configuration.Faults)}");
            _byModule[binding.ModuleId] = binding.Configuration;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetRegisteredModuleIds() => _byModule.Keys.ToList();

    /// <inheritdoc />
    public bool TryGetModuleConfiguration(string moduleId, out IntegrationConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(moduleId))
        {
            configuration = null!;
            return false;
        }

        return _byModule.TryGetValue(moduleId, out configuration!);
    }
}
