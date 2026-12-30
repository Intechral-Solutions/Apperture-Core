using Apperture.Core.Application.Integration;
using Apperture.ModuleSdk.Abstractions;

namespace Apperture.Core.Application.PlatformSettings;

/// <summary>The settings an integration can have: Apperture's own, those of every module, and the time limits of the modules' steps.</summary>
public sealed class CompositeIntegrationSettingDefinitionRegistry : IIntegrationSettingDefinitionRegistry
{
    private readonly IReadOnlyList<PlatformSettingDefinition> _definitions;
    private readonly Dictionary<string, PlatformSettingDefinition> _byKey = new(StringComparer.Ordinal);

    public CompositeIntegrationSettingDefinitionRegistry(
        IntegrationSettingDefinitionRegistry platformRegistry,
        IIntegrationConfigurationRegistry modules,
        IEnumerable<IModule> knownModules)
    {
        var list = new List<PlatformSettingDefinition>(platformRegistry.GetAll());
        foreach (var moduleId in modules.GetRegisteredModuleIds())
        {
            if (modules.TryGetModuleConfiguration(moduleId, out var configuration))
                list.AddRange(ModuleSettingDefinitions.For(moduleId, configuration.Settings));
        }

        list.AddRange(StepTimeLimitSettings.For(knownModules));

        // SQL Server compares keys without looking at capital letters.
        var taken = new Dictionary<string, PlatformSettingDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in list)
        {
            _byKey[definition.Key] = definition;
            if (!taken.TryAdd(definition.Key, definition))
            {
                throw new InvalidOperationException(
                    $"The setting '{definition.Key}' of module '{definition.ModuleId}' has the same name as a setting of {Owner(taken[definition.Key])}.");
            }
        }

        _definitions = list;
    }

    public IReadOnlyList<PlatformSettingDefinition> GetAll() => _definitions;

    public PlatformSettingDefinition? TryGet(string key) => _byKey.GetValueOrDefault(key);

    private static string Owner(PlatformSettingDefinition definition) =>
        definition.ModuleId is null ? "Apperture" : $"module '{definition.ModuleId}'";
}
