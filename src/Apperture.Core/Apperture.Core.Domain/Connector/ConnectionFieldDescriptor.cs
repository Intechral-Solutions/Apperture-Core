using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Core.Domain.Connector;

/// <summary>
/// Declares a single connection configuration or secret field for operator UX and documentation.
/// Not an executable operation surface.
/// </summary>
public sealed record ConnectionFieldDescriptor(
    string Key,
    string DisplayName,
    bool IsSecret,
    string? Description = null)
{
    /// <summary>What kind of value the field holds. It is stored as text all the same. Not used for a secret.</summary>
    public InputType Type { get; init; } = InputType.Text;

    public object? Min { get; init; }

    public object? Max { get; init; }

    public IReadOnlyList<InputChoice> Choices { get; init; } = [];

    /// <summary>The field as an input, for the form and for the check of what was entered.</summary>
    public InputField ToInput(bool required) => new()
    {
        Name = Key,
        Type = IsSecret ? InputType.Secret : Type,
        Label = DisplayName,
        Help = Description,
        Required = required,
        Min = IsSecret ? null : Min,
        Max = IsSecret ? null : Max,
        Choices = IsSecret ? [] : Choices,
    };
}
