using System.Globalization;
using Apperture.Management.Client;
using Apperture.Management.Ui.Forms;
using Apperture.Management.Ui.Shared;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Management.Ui.Client.Pages.Config;

/// <summary>Describes one setting as an input, so that settings use the same controls as every other form.</summary>
public static class PlatformSettingInputs
{
    /// <summary>A module's own description where there is one, or else what is known about a setting of Apperture itself.</summary>
    /// <param name="options">The choices, which may have been looked up.</param>
    public static InputField For(PlatformSettingResolvedDto row, IReadOnlyList<PlatformSettingAllowedValueDto>? options = null)
    {
        if (row.Input is { } declared)
            return declared;

        var type = TypeOf(row);
        return new InputField
        {
            Name = row.Key,
            Type = type,
            Label = row.DisplayName,
            Min = type switch
            {
                InputType.WholeNumber => (long?)row.MinInteger,
                InputType.Duration when TimeSpan.TryParse(row.MinDurationIso, CultureInfo.InvariantCulture, out var shortest) => shortest,
                _ => null,
            },
            Max = type == InputType.WholeNumber ? (long?)row.MaxInteger : null,
            Choices = type == InputType.Choice ? (options ?? []).Select(o => new InputChoice(o.Value, o.Label)).ToList() : [],
        };
    }

    /// <summary>Whether leaving the page would lose something typed in this row.</summary>
    public static bool IsChanged(PlatformSettingResolvedDto row, string? editValue, IReadOnlyList<string>? editValues)
    {
        if (PlatformSettingUiHelpers.IsSecret(row.InputKind, row.IsSensitive))
            return !string.IsNullOrWhiteSpace(editValue);
        if (row.Input is { } declared && declared.Type.IsStructured())
            return !InputFormModel.IsSame(declared, editValue, row.CurrentValue);
        return PlatformSettingUiHelpers.IsMultiSelect(row.InputKind)
            ? PlatformSettingUiHelpers.IsDirtyArray(editValues, row.CurrentValues)
            : PlatformSettingUiHelpers.IsDirty(editValue, row.CurrentValue);
    }

    private static InputType TypeOf(PlatformSettingResolvedDto row)
    {
        if (PlatformSettingUiHelpers.IsSecret(row.InputKind, row.IsSensitive))
            return InputType.Secret;
        if (PlatformSettingUiHelpers.IsSelect(row.InputKind))
            return InputType.Choice;
        if (Is(row.ValueType, "Boolean"))
            return InputType.YesNo;
        if (Is(row.ValueType, "Integer"))
            return InputType.WholeNumber;
        if (Is(row.ValueType, "Decimal"))
            return InputType.Decimal;
        if (Is(row.ValueType, "Duration"))
            return InputType.Duration;
        if (row.Key.EndsWith("TimeZoneId", StringComparison.OrdinalIgnoreCase))
            return InputType.TimeZone;
        return row.Key.EndsWith("Uri", StringComparison.OrdinalIgnoreCase) || row.Key.EndsWith("Url", StringComparison.OrdinalIgnoreCase)
            ? InputType.WebAddress
            : InputType.Text;
    }

    private static bool Is(string actual, string expected) => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
}
