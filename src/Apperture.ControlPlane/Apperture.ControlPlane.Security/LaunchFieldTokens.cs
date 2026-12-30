using System.Text.Json;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ControlPlane.Security;

/// <summary>How the management API describes an input. Its field names and the first six type names predate <see cref="InputType"/>.</summary>
internal static class LaunchFieldTokens
{
    /// <summary>The inputs a person can fill in.</summary>
    public static IEnumerable<InputField> OperatorFields(this InputSpecification? inputs) =>
        inputs?.Fields.Where(f => !f.PlatformSupplied) ?? [];

    public static string ApiType(this InputField field) =>
        field.Type switch
        {
            InputType.Text or InputType.LongText or InputType.WebAddress or InputType.TimeZone => "string",
            InputType.WholeNumber => "int",
            InputType.Decimal => "decimal",
            InputType.YesNo => "bool",
            InputType.Choice => "enum",
            InputType.DateTime => "datetime",
            InputType.Date => "date",
            InputType.Time => "time",
            InputType.Duration => "duration",
            _ => throw new ArgumentOutOfRangeException(nameof(field), field.Type, "Unknown input type."),
        };

    public static IReadOnlyList<string>? ApiChoices(this InputField field) =>
        field.Choices.Count == 0 ? null : field.Choices.Select(c => c.Value).ToList();

    /// <summary>Dates and times are typed into a text box, so the help says how to write them.</summary>
    public static string? ApiHelp(this InputField field) =>
        field.Type.ExpectedFormat() is { } format ? $"{field.Help} Format: {format}.".TrimStart() : field.Help;

    public static string? ApiDefaultJson(this InputField field) => ApiJson(field.Default);

    public static string? ApiJson(object? value) =>
        value is null ? null : JsonSerializer.Serialize(value, value.GetType());

    /// <summary>A limit as a number. Limits on dates and times have no place in the API's shape and are checked by the server only.</summary>
    public static decimal? ApiLimit(object? limit) =>
        limit switch
        {
            long whole => whole,
            decimal number => number,
            _ => null,
        };
}
