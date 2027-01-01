using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Core.Application.PlatformSettings;

/// <summary>
/// One advanced setting for each step of a workflow and for each operation, with which an operator changes its time limit for one
/// integration. Until then the limit of the module's author applies, or the worker's when the author set none.
/// </summary>
public static class StepTimeLimitSettings
{
    /// <summary>The longest limit that can be set anywhere. A worker's own maximum is usually shorter.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromDays(7);

    private static readonly TimeSpan Shortest = TimeSpan.FromSeconds(1);

    // A module's own settings cannot have a colon in their name, so they can never take one of these.
    private const string Prefix = "timeLimit:";
    private const int MaxKeyLength = 128;
    private static readonly Regex PlainPart = new("^[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant);

    public static string KeyOfStep(string workflowId, string stepName) => Key("workflow", workflowId, stepName);

    public static string KeyOfOperation(string operationId) => Key("operation", operationId);

    /// <exception cref="InvalidOperationException">
    /// Two names differ only in capital letters, which SQL Server does not tell apart, or a module's own limit is one that no operator could set.
    /// </exception>
    public static IReadOnlyList<PlatformSettingDefinition> For(IEnumerable<IModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var settings = new List<PlatformSettingDefinition>();
        foreach (var module in modules)
        {
            foreach (var workflow in module.GetDefinitionsAsync().ToBlockingEnumerable())
            {
                foreach (var step in workflow.StepNames.Distinct(StringComparer.Ordinal))
                {
                    settings.Add(Define(
                        workflow.ModuleId,
                        KeyOfStep(workflow.Id.Value, step),
                        $"Time limit: {workflow.Name}, step {step}",
                        workflow.StepTimeLimits.TryGetValue(step, out var limit) ? limit : null));
                }
            }

            if (module is not IOperationDefinitionProvider provider)
                continue;
            foreach (var operation in provider.GetOperationsAsync().ToBlockingEnumerable())
            {
                if (!string.IsNullOrWhiteSpace(operation.ModuleId))
                    settings.Add(Define(operation.ModuleId, KeyOfOperation(operation.Id.Value), $"Time limit: {operation.Name}", operation.TimeLimit));
            }
        }

        foreach (var same in settings.GroupBy(s => s.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            var (first, second) = (same.First(), same.Last());
            throw new InvalidOperationException(
                $"'{first.DisplayName}' of module '{first.ModuleId}' and '{second.DisplayName}' of module '{second.ModuleId}' have the same name, or differ only in capital letters. Rename the workflow, step or operation.");
        }

        // The setting starts at the author's limit, and a page cannot show a setting that starts at a value it does not accept.
        var unusable = settings.Where(s => s.Input!.Default is TimeSpan limit && (limit < Shortest || limit > Longest)).ToList();
        if (unusable.Count > 0)
        {
            throw new InvalidOperationException(
                "A time limit must be between 1 second and 7 days. These are not: "
                + string.Join("; ", unusable.Select(s => $"'{s.DisplayName}' of module '{s.ModuleId}' ({s.Input!.Default})")) + ".");
        }

        return settings;
    }

    private static PlatformSettingDefinition Define(string moduleId, string key, string label, TimeSpan? ofModule)
    {
        var unset = ofModule is null
            ? "When this is empty, the worker's own limit applies: 30 minutes, unless it was changed on the worker."
            : "The module sets the limit that is used until you change it.";
        return ModuleSettingDefinitions.For(moduleId, new InputField
        {
            Name = key,
            Type = InputType.Duration,
            Label = label,
            Help = $"How long this may run before it is told to stop and the run fails. {unset} A worker never allows more than its own maximum: 24 hours, unless it was changed on the worker.",
            Default = ofModule,
            Min = Shortest,
            Max = Longest,
        }) with { IsAdvanced = true };
    }

    /// <summary>Readable where it can be. Names that are too long for the column or do not fit in an address are stored as a hash.</summary>
    private static string Key(params string[] parts)
    {
        var key = Prefix + string.Join(':', parts);
        return key.Length <= MaxKeyLength && parts.All(p => PlainPart.IsMatch(p))
            ? key
            : Prefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', parts))));
    }
}
