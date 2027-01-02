using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>The values of a list, of several choices or of rows, in order. Two lists with the same values are equal.</summary>
public sealed class InputList(IEnumerable<object> items) : IReadOnlyList<object>, IEquatable<InputList>
{
    private readonly IReadOnlyList<object> _items = items.ToArray();

    public int Count => _items.Count;

    public object this[int index] => _items[index];

    public IEnumerator<object> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(InputList? other) => other is not null && _items.SequenceEqual(other._items);

    public override bool Equals(object? obj) => Equals(obj as InputList);

    public override int GetHashCode() => HashCode.Combine(_items.Count, _items.FirstOrDefault());

    /// <summary>The list as JSON, which is also how it is saved.</summary>
    public override string ToString() => InputSpecificationRules.Show(this);
}

/// <summary>The values of one row by column name. A column without a value is left out. Two rows with the same values are equal.</summary>
public sealed class InputRow(IReadOnlyDictionary<string, object?> values) : IReadOnlyDictionary<string, object?>, IEquatable<InputRow>
{
    private readonly Dictionary<string, object?> _values = new(values.Where(v => v.Value is not null), StringComparer.Ordinal);

    public int Count => _values.Count;

    public IEnumerable<string> Keys => _values.Keys;

    public IEnumerable<object?> Values => _values.Values;

    public object? this[string key] => _values[key];

    public bool ContainsKey(string key) => _values.ContainsKey(key);

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out object? value) => _values.TryGetValue(key, out value);

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _values.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(InputRow? other) =>
        other is not null && other.Count == Count && _values.All(v => other.TryGetValue(v.Key, out var value) && Equals(v.Value, value));

    public override bool Equals(object? obj) => Equals(obj as InputRow);

    public override int GetHashCode() => _values.Count;
}
