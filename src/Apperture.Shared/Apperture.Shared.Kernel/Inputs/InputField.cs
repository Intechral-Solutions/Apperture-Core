using System.Text.Json.Serialization;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>One value a choice input accepts.</summary>
public sealed record InputChoice(string Value, string? Label = null);

/// <summary>One input: what it is called, what it accepts and how it is explained.</summary>
/// <remarks>Immutable. Later additions, such as conditions and lookups, are new optional properties.</remarks>
[JsonConverter(typeof(InputFieldJsonConverter))]
public sealed class InputField
{
    public required string Name { get; init; }

    public required InputType Type { get; init; }

    public string? Label { get; init; }

    public string? Help { get; init; }

    public bool Required { get; init; }

    /// <summary>The value used when none is given, in the .NET type of <see cref="Type"/>. Null means there is no default.</summary>
    public object? Default { get; init; }

    /// <summary>The smallest value allowed, in the .NET type of <see cref="Type"/>.</summary>
    public object? Min { get; init; }

    /// <summary>The largest value allowed, in the .NET type of <see cref="Type"/>.</summary>
    public object? Max { get; init; }

    public int? MinLength { get; init; }

    public int? MaxLength { get; init; }

    public IReadOnlyList<InputChoice> Choices { get; init; } = [];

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
    public bool TryRead(object? raw, out object? value, out InputProblem? problem) => TryRead(raw, applyLimits: true, out value, out problem);

    /// <summary>A value of this input as text, written the way an operator types it.</summary>
    public static string ToText(object value) => InputSpecificationRules.Show(value);

    internal bool TryRead(object? raw, bool applyLimits, out object? value, out InputProblem? problem)
    {
        problem = null;
        if (!InputValueConverter.TryConvert(Type, raw, out value, out var reason))
        {
            problem = new InputProblem(Name, $"{DisplayName} {reason}");
            return false;
        }

        if (Required && value is string text && string.IsNullOrWhiteSpace(text))
            value = null;
        if (value is null)
            return true;

        if (applyLimits && InputSpecificationRules.LimitProblem(this, value) is { } limit)
        {
            problem = new InputProblem(Name, $"{DisplayName} {limit}");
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
