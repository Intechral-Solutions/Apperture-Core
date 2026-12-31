using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Core.Application.PlatformSettings;

/// <summary>Derives how a module's settings are stored and edited from the class that describes them.</summary>
public static class ModuleSettingDefinitions
{
    public static IReadOnlyList<PlatformSettingDefinition> For(string moduleId, InputSpecification settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Fields.Select(f => For(moduleId, f)).ToList();
    }

    internal static PlatformSettingDefinition For(string moduleId, InputField field)
    {
        var (valueType, inputKind) = field.Type switch
        {
            InputType.YesNo => (PlatformSettingValueType.Boolean, PlatformSettingInputKind.Toggle),
            InputType.WholeNumber => (PlatformSettingValueType.Integer, PlatformSettingInputKind.Number),
            InputType.Duration => (PlatformSettingValueType.Duration, PlatformSettingInputKind.Duration),
            InputType.Choice => (PlatformSettingValueType.String, PlatformSettingInputKind.Select),
            InputType.Secret => (PlatformSettingValueType.String, PlatformSettingInputKind.Secret),
            _ => (PlatformSettingValueType.String, PlatformSettingInputKind.Text),
        };

        return new PlatformSettingDefinition
        {
            Key = field.Name,
            DisplayName = field.Label ?? field.Name,
            Description = Describe(field),
            Category = PlatformSettingCategory.Integrations,
            ValueType = valueType,
            InputKind = inputKind,
            AllowedValueScopes = [PlatformSettingValueScopeKind.Integration],
            ConfigurationPath = $"Modules:{moduleId}:Settings:{field.Name}",
            // Blank means there is no default. It is shown as empty and never read as a value.
            DefaultValue = field.Default ?? "",
            AllowedValues = field.Choices.Count == 0
                ? null
                : field.Choices.Select(c => new PlatformSettingAllowedValue { Value = c.Value, Label = c.Label ?? c.Value }).ToList(),
            MinInteger = EditorLimit(field.Min),
            MaxInteger = EditorLimit(field.Max),
            MinDuration = field.Min as TimeSpan?,
            RequiresRestart = false,
            IsSensitive = field.Type == InputType.Secret,
            ModuleId = moduleId,
            Input = field,
        };
    }

    /// <summary>These are typed into a text box, so the description says how to write them.</summary>
    private static string Describe(InputField field) =>
        field.Type.ExpectedFormat() is { } format ? $"{field.Help} Format: {format}.".TrimStart() : field.Help ?? "";

    /// <summary>A limit the number box can show. The limits of the .NET type itself mean nothing to an operator.</summary>
    private static int? EditorLimit(object? limit) =>
        limit is long whole and > int.MinValue and < int.MaxValue ? (int)whole : null;
}
