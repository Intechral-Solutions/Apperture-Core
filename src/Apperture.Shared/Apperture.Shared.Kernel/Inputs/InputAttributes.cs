using System.Globalization;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>Names the input specification a class describes. Without it the id is the full name of the class and the version is 1.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class InputSpecAttribute(string id) : Attribute
{
    public string Id { get; } = id;

    /// <summary>Raise this when a change means saved values may no longer fit.</summary>
    public int Version { get; init; } = 1;
}

/// <summary>Describes one input. A property without it is still an input: its name and type are used.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class InputAttribute : Attribute
{
    /// <summary>The name of the value in a request. Defaults to the property name in camelCase.</summary>
    public string? Name { get; init; }

    /// <summary>What the operator sees. Defaults to the property name as words.</summary>
    public string? Label { get; init; }

    public string? Help { get; init; }

    /// <summary>Asks for text of several lines. For text only.</summary>
    public bool LongText { get; init; }

    /// <summary>The input may be left out even though the property cannot be null. The property's starting value is then used.</summary>
    public bool Optional { get; init; }

    /// <summary>
    /// Apperture supplies this value itself, for example when it retries one failed item. It is never shown on a form, and a
    /// launch that names it is refused.
    /// </summary>
    public bool PlatformSupplied { get; init; }
}

/// <summary>
/// The smallest and largest value allowed, both included. Give decimals, dates and times as text, because C# attributes cannot
/// hold them. Leave out one side when it has no limit. For a list it applies to each value.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class InputRangeAttribute : Attribute
{
    public InputRangeAttribute()
    {
    }

    public InputRangeAttribute(long min, long max)
        : this(min.ToString(CultureInfo.InvariantCulture), max.ToString(CultureInfo.InvariantCulture))
    {
    }

    public InputRangeAttribute(string min, string max)
    {
        Min = min;
        Max = max;
    }

    public string? Min { get; init; }

    public string? Max { get; init; }
}

/// <summary>Makes a <see cref="decimal"/> an amount of money. The currency is shown beside the input and cannot be chosen.</summary>
/// <param name="currency">The three letters of the currency, such as "USD".</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class InputMoneyAttribute(string currency) : Attribute
{
    public string Currency { get; } = currency;

    /// <summary>The most decimals an amount may have.</summary>
    public int Decimals { get; init; } = 2;
}

/// <summary>How many values a list, or how many rows a table, may have. Without it a form accepts up to 1000.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class InputItemsAttribute(int max) : Attribute
{
    public int Max { get; } = max;

    public int Min { get; init; }
}

/// <summary>The longest text allowed and, when set, the shortest. For a list it applies to each value.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class InputLengthAttribute(int max) : Attribute
{
    public int Max { get; } = max;

    public int Min { get; init; }
}

/// <summary>
/// The values an operator may choose from. An enum property needs no list: its members are the choices. On a list of text it
/// lets the operator choose several.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class InputChoicesAttribute(params string[] values) : Attribute
{
    public IReadOnlyList<string> Values { get; } = values;
}

/// <summary>
/// The input uses this setting of the integration when nothing is given for it. The setting is saved for the integration, so
/// every run and schedule follows it until a value is given. A setting without a saved value leaves the input's own default.
/// </summary>
/// <remarks>
/// The setting must have the same type, belong to the same module and allow nothing that the input refuses. An input without a
/// default takes the setting's. Blank text counts as nothing given, so an operator cannot replace a text setting with no text.
/// </remarks>
/// <example><code>[FromSetting(typeof(ImportSettings), nameof(ImportSettings.MaxRows))]</code></example>
[AttributeUsage(AttributeTargets.Property)]
public sealed class FromSettingAttribute(Type settings, string property) : Attribute
{
    public Type Settings { get; } = settings;

    public string Property { get; } = property;
}
