using System.Collections;
using System.Text.Json;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>
/// Reads inputs that hold several values: a list, several choices, or rows. Each value follows the rules of its own type, and a
/// blank one counts as not given, as it does everywhere else.
/// </summary>
internal static class InputStructures
{
    /// <summary>The most values any input holds. A form and a saved request are no place for a data file.</summary>
    public const int Most = 1000;

    /// <summary>How many problems one message names. The rest are counted.</summary>
    private const int Named = 5;

    /// <summary>One value is written on one line, so text of several lines cannot be in a list.</summary>
    public static bool CanBeListed(InputType type) =>
        !type.IsStructured() && type is not (InputType.LongText or InputType.YesNo or InputType.Choice or InputType.Secret);

    public static bool CanBeColumn(InputType type) => !type.IsStructured() && type != InputType.Secret;

    /// <summary>True with a null value when nothing was given, which includes a list with only blank values.</summary>
    public static bool TryRead(InputField field, object? raw, InputCheckOptions options, out object? value, out string? problem)
    {
        value = null;
        problem = null;
        if (!TryOpen(raw, out var items))
        {
            problem = field.Type == InputType.Rows ? "must be a list of rows." : "must be a list of values.";
            return false;
        }

        // Counted before anything is read, so that a very long list costs nothing.
        if (options.ApplyLimits && items.Count > Most && items.Count(i => !IsBlank(i)) > Most)
        {
            problem = $"must have {Most} {Noun(field, Most)} or fewer.";
            return false;
        }

        var kept = new List<object>();
        var problems = new List<string>();
        var row = field.Type == InputType.Rows ? new InputSpecification("row", 1, field.Columns) : null;
        var item = row is null ? field.Item : null;
        for (var i = 0; i < items.Count; i++)
        {
            if (row is not null)
                ReadRow(row, items[i], i + 1, options, kept, problems);
            else if (!item!.TryReadValue(items[i], options, out var read, out var reason))
                problems.Add($"Item {i + 1} {reason}");
            else if (options.ApplyLimits && read is string text && text.Contains('\n'))
                problems.Add($"Item {i + 1} must be on one line.");
            else if (read is not null && !IsBlank(read))
                kept.Add(read);
        }

        if (problems.Count > 0)
        {
            var more = problems.Count > Named ? $" There are {problems.Count - Named} more." : "";
            problem = "has values that cannot be used. " + string.Join(" ", problems.Take(Named)) + more;
            return false;
        }

        if (kept.Count == 0)
            return true;
        if (field.Type == InputType.SeveralChoices)
            kept = InOrder(field, kept);
        if (options.ApplyLimits && CountProblem(field, kept.Count) is { } count)
        {
            problem = count;
            return false;
        }

        value = new InputList(kept);
        return true;
    }

    /// <summary>What the values are called in a sentence.</summary>
    public static string Noun(InputField field, int count) =>
        (field.Type, count) switch
        {
            (InputType.Rows, 1) => "row",
            (InputType.Rows, _) => "rows",
            (InputType.SeveralChoices, 1) => "choice",
            (InputType.SeveralChoices, _) => "choices",
            (_, 1) => "value",
            _ => "values",
        };

    private static string? CountProblem(InputField field, int count)
    {
        if (field.MinItems is { } min && count < min)
            return $"must have {min} {Noun(field, min)} or more.";
        return field.MaxItems is { } max && count > max ? $"must have {max} {Noun(field, max)} or fewer." : null;
    }

    private static void ReadRow(InputSpecification columns, object? raw, int number, InputCheckOptions options, List<object> kept, List<string> problems)
    {
        if (IsBlank(raw))
            return;
        if (!TryOpenRow(raw, out var cells))
        {
            problems.Add($"Row {number} must be a set of named values.");
            return;
        }

        if (cells.Values.All(IsBlank))
            return;
        // A cell that was cleared is the same as one that was never filled in. A column nobody declared is still reported.
        var filled = cells.Where(c => !IsBlank(c.Value) || columns.Find(c.Key) is null).ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);
        var result = columns.Check(filled, options);
        problems.AddRange(result.Problems.Select(p => $"Row {number}: {p.Message}"));
        kept.Add(new InputRow(result.Values));
    }

    /// <summary>In the order of the declaration and each once, so that the same selection is always the same value.</summary>
    private static List<object> InOrder(InputField field, List<object> chosen)
    {
        var declared = field.Choices.Select(c => (object)c.Value).Where(chosen.Contains).ToList();
        return [.. declared, .. chosen.Except(declared)];
    }

    /// <summary>Forms and settings pass a list on as text that holds JSON.</summary>
    private static bool TryOpen(object? raw, out IReadOnlyList<object?> items)
    {
        items = [];
        if (raw is JsonElement { ValueKind: JsonValueKind.String } quoted)
            raw = quoted.GetString();
        if (raw is string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return true;
            try
            {
                using var document = JsonDocument.Parse(text);
                raw = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                return false;
            }
        }

        switch (raw)
        {
            case null or JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined }:
                return true;
            case JsonElement { ValueKind: JsonValueKind.Array } json:
                items = json.EnumerateArray().Select(e => (object?)e).ToList();
                return true;
            case JsonElement or IDictionary or IReadOnlyDictionary<string, object?>:
                return false;
            case IEnumerable values:
                items = values.Cast<object?>().ToList();
                return true;
            default:
                return false;
        }
    }

    private static bool TryOpenRow(object? raw, out IReadOnlyDictionary<string, object?> cells)
    {
        cells = new Dictionary<string, object?>();
        switch (raw)
        {
            case JsonElement { ValueKind: JsonValueKind.Object } json:
                var read = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var cell in json.EnumerateObject())
                    read[cell.Name] = cell.Value;
                cells = read;
                return true;
            case IReadOnlyDictionary<string, object?> values:
                cells = values;
                return true;
            default:
                return false;
        }
    }

    private static bool IsBlank(object? raw) =>
        raw switch
        {
            null => true,
            string text => string.IsNullOrWhiteSpace(text),
            JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => true,
            JsonElement { ValueKind: JsonValueKind.String } json => string.IsNullOrWhiteSpace(json.GetString()),
            _ => false,
        };
}
