using System.Reflection;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ModuleSdk.Integration.Configuration;

/// <summary>Refuses modules whose settings or connections are faulty, or whose inputs name a setting they cannot use, or that carry an input file for nothing. Hosts call it while they start.</summary>
public static class IntegrationConfigurationValidator
{
    /// <exception cref="InvalidOperationException">Names the module and the setting, connection or procedure of every fault.</exception>
    public static void ThrowIfInvalid(IEnumerable<IModule> modules)
    {
        var faults = new List<string>();
        var ownerBySetting = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var given = modules.ToList();
        var used = new List<InputSpecification>();
        foreach (var module in given)
        {
            var manifest = module.GetManifest();
            var configuration = (module as IIntegrationConfigurationContributor)?.GetIntegrationConfiguration() ?? IntegrationConfiguration.Empty;
            used.Add(configuration.Settings);
            foreach (var (owner, inputs) in DeclaredInputs(module, manifest))
            {
                used.Add(inputs);
                foreach (var input in inputs.Fields.Where(i => i.FromSetting is not null))
                {
                    if (configuration.Settings.Find(input.FromSetting!) is { } setting)
                        faults.AddRange(input.FindSettingFaults(setting).Select(f => $"module '{manifest.Id}', {owner}: {f}"));
                    else
                        faults.Add($"module '{manifest.Id}', {owner}: Input '{input.Name}' takes its value from the setting '{input.FromSetting}', which this module does not describe with WithSettings.");
                }
            }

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

        faults.AddRange(InputFileFaults(given, used));
        if (faults.Count > 0)
            throw new InvalidOperationException("The host cannot start because these module settings or connections are faulty: " + string.Join(" ", faults));
    }

    /// <summary>Looks in the assembly of every module and of every class that describes inputs, which may be another one.</summary>
    private static IEnumerable<string> InputFileFaults(List<IModule> modules, List<InputSpecification> used)
    {
        var assemblies = modules.Select(m => m.GetType().Assembly).Concat(used.SelectMany(InputFiles.AssembliesOf)).Distinct();
        foreach (var assembly in assemblies)
        {
            var here = modules.Where(m => m.GetType().Assembly == assembly).ToList();
            // Only with all modules of an assembly present is it certain that nothing else uses a file.
            var isComplete = here.Count > 0 && !assembly.IsDynamic
                && InputFiles.ClassesIn(assembly, out var allLoaded).Where(typeof(IModule).IsAssignableFrom).All(t => here.Any(m => m.GetType() == t))
                && allLoaded;
            var owner = here.Count > 0 ? $"module '{here[0].GetManifest().Id}'" : $"assembly '{assembly.GetName().Name}'";
            foreach (var fault in InputFiles.FindFaults(assembly, isComplete ? used.Where(s => InputFiles.AssemblyOf(s) == assembly) : null))
                yield return $"{owner}: {fault}";
        }
    }

    private static IEnumerable<(string Owner, InputSpecification Inputs)> DeclaredInputs(IModule module, ModuleManifest? manifest)
    {
        foreach (var procedure in manifest?.Procedures ?? [])
        {
            if (procedure.Inputs is { } inputs)
                yield return ($"procedure '{procedure.Id}'", inputs);
        }

        if (module is not IOperationDefinitionProvider provider)
            yield break;
        foreach (var operation in provider.GetOperationsAsync().ToBlockingEnumerable())
        {
            if (operation.Inputs is { } inputs)
                yield return ($"operation '{operation.Id.Value}'", inputs);
        }
    }
}
