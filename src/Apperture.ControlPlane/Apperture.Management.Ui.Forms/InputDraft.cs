using System.Text.Json;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Management.Ui.Forms;

/// <summary>
/// The text of an input that holds several values: JSON, with every value as it was typed. A value that cannot be used yet, and a
/// line or row that is still empty, are kept in it, so that nothing disappears while the operator types.
/// </summary>
internal static class InputDraft
{
    /// <summary>Null when the text is not a list.</summary>
    public static IReadOnlyList<string>? Values(string text) => Items(text)?.Select(AsTyped).ToList();

    /// <summary>Null when the text is not a list of rows.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, string>>? Rows(string text) =>
        Items(text) is { } items && items.All(i => i.ValueKind == JsonValueKind.Object)
            ? items.Select(i => (IReadOnlyDictionary<string, string>)i.EnumerateObject()
                .GroupBy(c => c.Name, StringComparer.Ordinal)
                .ToDictionary(c => c.Key, c => AsTyped(c.Last().Value), StringComparer.Ordinal)).ToList()
            : null;

    public static string Write(IReadOnlyList<string> values) => values.All(string.IsNullOrWhiteSpace) ? "" : JsonSerializer.Serialize(values);

    /// <summary>Rows stay in the text while they are empty: the operator added them to fill them in.</summary>
    public static string Write(IReadOnlyList<IReadOnlyDictionary<string, string>> rows) => rows.Count == 0 ? "" : JsonSerializer.Serialize(rows);

    /// <summary>True when the text gives this input no value.</summary>
    public static bool IsBlank(InputField field, string? text) =>
        string.IsNullOrWhiteSpace(text) || (field.Type.IsStructured() && field.TryRead(text, out var value, out _) && value is null);

    /// <summary>True when both texts mean the same value, also when a number in a list was typed again.</summary>
    public static bool IsSame(InputField field, string? left, string? right) =>
        string.Equals(left, right, StringComparison.Ordinal)
        || (field.Type.IsStructured() && field.TryRead(left, out var one, out _) && field.TryRead(right, out var other, out _) && Equals(one, other));

    private static List<JsonElement>? Items(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Array ? document.RootElement.EnumerateArray().Select(e => e.Clone()).ToList() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string AsTyped(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Null or JsonValueKind.Undefined => "",
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => value.GetRawText(),
        };
}
