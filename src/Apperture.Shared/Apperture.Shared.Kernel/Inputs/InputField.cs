using System.Text.Json.Serialization;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>One value a choice input accepts.</summary>
public sealed record InputChoice(string Value, string? Label = null);

/// <summary>One input: what it is called, what it accepts and how it is explained.</summary>
/// <remarks>Immutable. Later additions, such as conditions and lookups, are new optional properties.</remarks>
[JsonConverter(typeof(InputFieldJsonConverter))]
public sealed record InputField
{
    public required string Name { get; init; }

    public required InputType Type { get; init; }

    public string? Label { get; init; }

    public string? Help { get; init; }

    public bool Required { get; init; }

    /// <summary>The value used when none is given, in the .NET type of <see cref="Type"/>. Null means there is no default.</summary>
    public object? Default { get; init; }

    /// <summary>The smallest value allowed, in the .NET type of <see cref="Type"/>. For a list this is about each value, as are the other limits except <see cref="MinItems"/> and <see cref="MaxItems"/>.</summary>
    public object? Min { get; init; }

    /// <summary>The largest value allowed, in the .NET type of <see cref="Type"/>.</summary>
    public object? Max { get; init; }

    public int? MinLength { get; init; }

    public int? MaxLength { get; init; }

    public IReadOnlyList<InputChoice> Choices { get; init; } = [];

    /// <summary>The three letters of the currency of an amount of money.</summary>
    public string? Currency { get; init; }

    /// <summary>The most decimals an amount of money may have.</summary>
    public int? Decimals { get; init; }

    /// <summary>The type of each value of a list.</summary>
    public InputType? ItemType { get; init; }

    /// <summary>The fewest values or rows, once there are any.</summary>
    public int? MinItems { get; init; }

    public int? MaxItems { get; init; }

    /// <summary>The columns of a table of rows. Each is an input with a simple type.</summary>
    public IReadOnlyList<InputField> Columns { get; init; } = [];

    /// <summary>One value of a list, or of several choices, as an input of its own. Null for every other type.</summary>
    [JsonIgnore]
    public InputField? Item =>
        Type is not (InputType.List or InputType.SeveralChoices) ? null : this with
        {
            Type = Type == InputType.List ? ItemType ?? InputType.Text : InputType.Choice,
            ItemType = null,
            Choices = Type == InputType.List ? [] : Choices,
            Required = false,
            Default = null,
            MinItems = null,
            MaxItems = null,
            FromSetting = null,
        };

    /// <summary>Apperture supplies this value; it is never shown on a form or accepted at launch.</summary>
    public bool PlatformSupplied { get; init; }

    /// <summary>The stored name of the integration setting that is used when nothing is given. Null when there is none.</summary>
    public string? FromSetting { get; init; }

    /// <summary>
    /// Why this input cannot take its value from <paramref name="setting"/>. Empty when every value the setting may hold is also
    /// a value of this input, and both fall back on the same default.
    /// </summary>
    public IReadOnlyList<string> FindSettingFaults(InputField setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return InputSpecificationRules.SettingFaults(this, setting).Select(m => $"Input '{Name}' {m}").ToList();
    }

    /// <summary>
    /// Reads one value as this input's type. False with a problem that can be shown when it cannot be read or breaks a limit.
    /// True with a null value when nothing was given.
    /// </summary>
    public bool TryRead(object? raw, out object? value, out InputProblem? problem) =>
        TryRead(raw, InputCheckOptions.Launch, out value, out problem);

    /// <summary>A value of this input as text, written the way an operator types it.</summary>
    public static string ToText(object value) => InputSpecificationRules.Show(value);

    /// <summary>
    /// A saved value in words, for a page that only shows it. Values of a list are separated by commas, and each row names its
    /// columns. A value that cannot be read is shown as it was saved.
    /// </summary>
    /// <param name="raw">The value, also when it was saved as JSON or text.</param>
    /// <param name="show">Writes one simple value of an input. By default as an operator types it.</param>
    public string Describe(object? raw, Func<InputField, string, string>? show = null)
    {
        if (!TryReadValue(raw, InputCheckOptions.AcceptedRun, out var value, out _) || value is null)
            return raw?.ToString() ?? "";
        return value is not InputList list
            ? One(this, value)
            : string.Join(Type == InputType.Rows ? "; " : ", ", list.Select(v => v is InputRow row
                ? string.Join(", ", Columns.Where(c => row.ContainsKey(c.Name)).Select(c => $"{c.Label ?? c.Name}: {One(c, row[c.Name]!)}"))
                : One(Item!, v)));

        string One(InputField field, object one) => show?.Invoke(field, ToText(one)) ?? ToText(one);
    }

    internal bool TryRead(object? raw, InputCheckOptions options, out object? value, out InputProblem? problem)
    {
        problem = TryReadValue(raw, options, out value, out var reason) ? null : new InputProblem(Name, $"{DisplayName} {reason}");
        return problem is null;
    }

    /// <summary>False with a reason that completes a sentence about this input.</summary>
    internal bool TryReadValue(object? raw, InputCheckOptions options, out object? value, out string? reason)
    {
        if (Type.IsStructured())
            return InputStructures.TryRead(this, raw, options, out value, out reason);
        if (!InputValueConverter.TryConvert(Type, raw, out value, out reason))
            return false;

        if (Required && value is string text && string.IsNullOrWhiteSpace(text))
            value = null;
        if (value is null)
            return true;

        if (options.ApplyLimits && InputSpecificationRules.LimitProblem(this, value) is { } limit)
        {
            reason = limit;
            return false;
        }

        if (Type == InputType.Choice)
            value = InputSpecificationRules.MatchChoice(this, (string)value) ?? value;
        return true;
    }

    /// <summary>The label with the request name beside it, so that an operator and an API caller both recognise the field.</summary>
    public string DisplayName =>
        string.IsNullOrWhiteSpace(Label) || string.Equals(Label, Name, StringComparison.OrdinalIgnoreCase) ? Name : $"{Label} ({Name})";
}
