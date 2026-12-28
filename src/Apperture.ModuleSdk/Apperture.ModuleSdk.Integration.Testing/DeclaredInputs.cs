using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ModuleSdk.Integration.Testing;

/// <summary>A step looked up a value that its procedure or operation does not declare. No operator could ever supply it.</summary>
public sealed class UndeclaredInputException(string name, string specificationId)
    : Exception($"A step looked up the input '{name}', which '{specificationId}' does not declare. Add it to the input class, or read it from the step context.")
{
    public string InputName { get; } = name;
}

/// <summary>Step parameters that refuse the lookup of an undeclared name, which would otherwise look like a value that was not given.</summary>
internal sealed class DeclaredInputs(InputSpecification inputs, IReadOnlyDictionary<string, object?> values) : IReadOnlyDictionary<string, object?>
{
    public object? this[string key] => values[Declared(key)];

    public IEnumerable<string> Keys => values.Keys;

    public IEnumerable<object?> Values => values.Values;

    public int Count => values.Count;

    public bool ContainsKey(string key) => values.ContainsKey(Declared(key));

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out object? value) => values.TryGetValue(Declared(key), out value);

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => values.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>The worker adds its own keys under a reserved prefix.</summary>
    private string Declared(string key) =>
        inputs.Find(key) is not null || key.StartsWith("__apperture", StringComparison.Ordinal)
            ? key
            : throw new UndeclaredInputException(key, inputs.Id);
}
