using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ModuleSdk.Abstractions;

/// <summary>Refuses modules whose declared inputs are faulty. Hosts call it while they start.</summary>
public static class ModuleInputValidator
{
    /// <exception cref="InvalidOperationException">Names the module, the procedure or operation, and the input of every fault.</exception>
    public static void ThrowIfInvalid(IEnumerable<IModule> modules)
    {
        var faults = new List<string>();
        foreach (var module in modules)
        {
            var manifest = module.GetManifest();
            foreach (var procedure in manifest?.Procedures ?? [])
                Collect($"module '{manifest!.Id}', procedure '{procedure.Id}'", procedure.Inputs);

            if (module is IOperationDefinitionProvider provider)
            {
                foreach (var operation in provider.GetOperationsAsync().ToBlockingEnumerable())
                    Collect($"module '{manifest?.Id}', operation '{operation.Id.Value}'", operation.Inputs);
            }
        }

        if (faults.Count > 0)
            throw new InvalidOperationException("The host cannot start because these module inputs are faulty: " + string.Join(" ", faults));

        void Collect(string owner, InputSpecification? inputs)
        {
            foreach (var fault in inputs?.Faults ?? [])
                faults.Add($"{owner}: {fault.Message}");
            foreach (var secret in inputs?.Fields.Where(f => f.Type == InputType.Secret) ?? [])
                faults.Add($"{owner}: Input '{secret.Name}' is a secret. A run keeps the values it was started with, so make it a setting.");
        }
    }
}
