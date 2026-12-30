using Apperture.ModuleSdk.Abstractions;

namespace Apperture.ModuleSdk.Integration.Configuration;

/// <summary>Refuses modules whose settings or connections are faulty. Hosts call it while they start.</summary>
public static class IntegrationConfigurationValidator
{
    /// <exception cref="InvalidOperationException">Names the module and the setting, connection or procedure of every fault.</exception>
    public static void ThrowIfInvalid(IEnumerable<IModule> modules)
    {
        var faults = new List<string>();
        var ownerBySetting = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modules)
        {
            if (module is not IIntegrationConfigurationContributor contributor)
                continue;

            var manifest = module.GetManifest();
            var configuration = contributor.GetIntegrationConfiguration();
            faults.AddRange(configuration.Faults.Select(f => $"module '{manifest.Id}': {f}"));

            foreach (var procedure in configuration.Procedures)
            {
                if (!string.IsNullOrWhiteSpace(procedure.ProcedureId)
                    && manifest.Procedures?.Any(p => string.Equals(p.Id, procedure.ProcedureId, StringComparison.Ordinal)) != true)
                {
                    faults.Add($"module '{manifest.Id}': It lists the needs of procedure '{procedure.ProcedureId}', which it does not have.");
                }
            }

            // Saved values and secrets are stored under the name alone.
            foreach (var name in configuration.Settings.Fields.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!ownerBySetting.TryAdd(name, manifest.Id))
                    faults.Add($"module '{manifest.Id}': Setting '{name}' has the same name as a setting of module '{ownerBySetting[name]}'. Start the name with the module's own name.");
            }
        }

        if (faults.Count > 0)
            throw new InvalidOperationException("The host cannot start because these module settings or connections are faulty: " + string.Join(" ", faults));
    }
}
