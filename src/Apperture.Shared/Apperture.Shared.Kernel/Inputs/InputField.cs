namespace Apperture.Shared.Kernel.Inputs;

/// <summary>One value a choice input accepts.</summary>
public sealed record InputChoice(string Value, string? Label = null);

/// <summary>One input: what it is called, what it accepts and how it is explained.</summary>
/// <remarks>Immutable. Later additions, such as conditions and lookups, are new optional properties.</remarks>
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

    /// <summary>The label with the request name beside it, so that an operator and an API caller both recognise the field.</summary>
    internal string DisplayName =>
        string.IsNullOrWhiteSpace(Label) || string.Equals(Label, Name, StringComparison.OrdinalIgnoreCase) ? Name : $"{Label} ({Name})";
}
