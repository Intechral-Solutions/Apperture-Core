using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>
/// Finds the input files that an assembly carries. An input file is an embedded resource whose name ends in
/// <c>.inputs.json</c>. Its <c>id</c> says which input specification it belongs to, so the folder does not matter.
/// </summary>
public static class InputFiles
{
    private const string Suffix = ".inputs.json";
    private static readonly ConcurrentDictionary<Assembly, IReadOnlyList<Found>> ByAssembly = new();

    /// <summary>
    /// What is wrong with the files of an assembly as such: one that cannot be read, whose id no class of the assembly has, or
    /// that has the same id as another file. The faults of what is in a file belong to its specification.
    /// </summary>
    public static IReadOnlyList<string> FindFaults(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var files = In(assembly);
        if (files.Count == 0)
            return [];

        var ids = InputClassReader.IdsIn(assembly);
        var faults = files.Where(f => f.Problem is not null).Select(f => $"The input file '{f.Name}' {f.Problem}").ToList();
        foreach (var sameId in files.Where(f => f.Id is not null).GroupBy(f => f.Id!, StringComparer.Ordinal))
        {
            if (sameId.Count() > 1)
                faults.Add($"The input files {string.Join(" and ", sameId.Select(f => $"'{f.Name}'"))} have the same id '{sameId.Key}'.");
            if (!ids.Contains(sameId.Key))
                faults.Add($"The input file '{sameId.First().Name}' is for the inputs '{sameId.Key}', which no class in {assembly.GetName().Name} describes. Check its id.");
        }

        return faults;
    }

    internal static (string Name, string Json)? Find(Assembly assembly, string id) =>
        In(assembly).FirstOrDefault(f => f.Id == id) is { } file ? (file.Name, file.Json) : null;

    private static IReadOnlyList<Found> In(Assembly assembly) =>
        // An assembly made at run time, as test doubles are, has no files and refuses the question.
        assembly.IsDynamic
            ? []
            : ByAssembly.GetOrAdd(assembly, a => a.GetManifestResourceNames()
                .Where(n => n.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal)
                .Select(n => Open(a, n))
                .ToList());

    private static Found Open(Assembly assembly, string name)
    {
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        var json = reader.ReadToEnd();
        try
        {
            using var document = JsonDocument.Parse(json);
            var id = document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("id", out var value)
                ? InputSpecificationJson.Text(value)
                : null;
            return new Found(name, json, id, string.IsNullOrWhiteSpace(id) ? "has no id, so it is not known which inputs it describes." : null);
        }
        catch (JsonException ex)
        {
            return new Found(name, json, null, "is not valid JSON. " + ex.Message);
        }
    }

    private sealed record Found(string Name, string Json, string? Id, string? Problem);
}
