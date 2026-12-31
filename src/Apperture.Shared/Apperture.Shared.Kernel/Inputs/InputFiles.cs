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
    /// What is wrong with the files of an assembly as such: one that cannot be read, that describes nothing, or that has the same id
    /// as another file. The faults of what is in a file belong to its specification.
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="used">
    /// Every specification that comes from this assembly. A file for anything else is a fault. Leave it out when the assembly may
    /// serve modules that this host does not have: then it is enough that some class has the id.
    /// </param>
    public static IReadOnlyList<string> FindFaults(Assembly assembly, IEnumerable<InputSpecification>? used = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var files = In(assembly);
        if (files.Count == 0)
            return [];

        var usedIds = used?.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var ids = InputClassReader.IdsIn(assembly);
        var faults = files.Where(f => f.Problem is not null).Select(f => $"The input file '{f.Name}' {f.Problem}").ToList();
        foreach (var sameId in files.Where(f => f.Id is not null).GroupBy(f => f.Id!, StringComparer.Ordinal))
        {
            if (sameId.Count() > 1)
                faults.Add($"The input files {string.Join(" and ", sameId.Select(f => $"'{f.Name}'"))} have the same id '{sameId.Key}'.");
            if (!ids.Contains(sameId.Key))
                faults.Add($"The input file '{sameId.First().Name}' is for the inputs '{sameId.Key}', which no class in {assembly.GetName().Name} describes. Check its id.");
            else if (usedIds?.Contains(sameId.Key) == false)
                faults.Add($"The input file '{sameId.First().Name}' is for the class with the id '{sameId.Key}', which no procedure, operation or settings of the module use. The columns of a table are described under 'columns' in the file of its inputs.");
        }

        return faults;
    }

    /// <summary>The assembly of the class that a specification was read from. Null when it was made in another way.</summary>
    public static Assembly? AssemblyOf(InputSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(specification);
        return specification.Class?.Assembly;
    }

    /// <summary>Every assembly with a class that a specification was read from, including those of the rows of its tables.</summary>
    public static IEnumerable<Assembly> AssembliesOf(InputSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(specification);
        return specification.RowClasses.Append(specification.Class).OfType<Type>().Select(c => c.Assembly).Distinct();
    }

    /// <summary>The classes of an assembly that can be made.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="isComplete">False when a class was left out, because something it needs is not on this machine.</param>
    public static IReadOnlyList<Type> ClassesIn(Assembly assembly, out bool isComplete)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        isComplete = true;
        Type?[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types;
            isComplete = false;
        }

        return types.OfType<Type>().Where(t => t is { IsClass: true, IsAbstract: false }).ToList();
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
