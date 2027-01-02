using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>The one reader and writer of saved input specifications.</summary>
/// <remarks>A property this version does not know is refused: ignoring it could switch off a rule its author relied on.</remarks>
internal static class InputSpecificationJson
{
    public static string Write(InputSpecification spec)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("id", spec.Id);
            json.WriteNumber("version", spec.Version);
            json.WriteStartArray("fields");
            foreach (var field in spec.Fields)
                WriteField(json, field);
            json.WriteEndArray();
            if (spec.Groups.Count > 0)
            {
                json.WriteStartArray("groups");
                foreach (var group in spec.Groups)
                {
                    json.WriteStartObject();
                    json.WriteString("title", group.Title);
                    if (group.Help is not null)
                        json.WriteString("help", group.Help);
                    json.WriteStartArray("fields");
                    foreach (var name in group.Fields)
                        json.WriteStringValue(name);
                    json.WriteEndArray();
                    json.WriteEndObject();
                }

                json.WriteEndArray();
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static InputSpecification Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var faults = new List<InputProblem>();
        InputSpecification spec;
        try
        {
            using var document = JsonDocument.Parse(text);
            spec = ReadSpecification(document.RootElement, faults);
        }
        catch (JsonException ex)
        {
            throw new InputSpecificationException("The input specification is not valid JSON. " + ex.Message, [new InputProblem("", ex.Message)]);
        }

        spec.ThrowIfFaulty();
        return spec;
    }

    /// <summary>Reads one input on its own. A faulty one is refused with every fault named.</summary>
    /// <remarks>It needs a name, which is not judged. Apperture's own settings have names that a module may not use, so that no module can take one.</remarks>
    public static InputField ReadOne(JsonElement json)
    {
        var faults = new List<InputProblem>();
        var field = ReadField(json, faults);
        if (field is not null)
        {
            faults.AddRange(InputSpecificationRules.FaultsApartFromName(field));
            if (string.IsNullOrWhiteSpace(field.Name))
                faults.Add(new InputProblem("", "An input has no name."));
        }

        if (faults.Count > 0)
            throw new InputSpecificationException("The description of an input is faulty. " + string.Join(" ", faults.Select(f => f.Message)), faults);
        return field!;
    }

    public static void WriteField(Utf8JsonWriter json, InputField field)
    {
        json.WriteStartObject();
        json.WriteString("name", field.Name);
        json.WriteString("type", field.Type.Token());
        if (field.Label is not null)
            json.WriteString("label", field.Label);
        if (field.Help is not null)
            json.WriteString("help", field.Help);
        if (field.Required)
            json.WriteBoolean("required", true);
        WriteValue(json, "default", field.Default);
        WriteValue(json, "min", field.Min);
        WriteValue(json, "max", field.Max);
        if (field.MinLength is { } minLength)
            json.WriteNumber("minLength", minLength);
        if (field.MaxLength is { } maxLength)
            json.WriteNumber("maxLength", maxLength);
        if (field.Currency is not null)
            json.WriteString("currency", field.Currency);
        if (field.Decimals is { } decimals)
            json.WriteNumber("decimals", decimals);
        if (field.ItemType is { } itemType)
            json.WriteString("itemType", itemType.Token());
        if (field.MinItems is { } minItems)
            json.WriteNumber("minItems", minItems);
        if (field.MaxItems is { } maxItems)
            json.WriteNumber("maxItems", maxItems);
        if (field.Columns.Count > 0)
        {
            json.WriteStartArray("columns");
            foreach (var column in field.Columns)
                WriteField(json, column);
            json.WriteEndArray();
        }

        if (field.Choices.Count > 0)
        {
            json.WriteStartArray("choices");
            foreach (var choice in field.Choices)
            {
                json.WriteStartObject();
                json.WriteString("value", choice.Value);
                if (choice.Label is not null)
                    json.WriteString("label", choice.Label);
                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        if (field.PlatformSupplied)
            json.WriteBoolean("platformSupplied", true);
        if (field.FromSetting is not null)
            json.WriteString("fromSetting", field.FromSetting);
        json.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter json, string name, object? value)
    {
        if (value is null)
            return;
        json.WritePropertyName(name);
        // The same form a saved request holds, so the converter reads both.
        JsonSerializer.Serialize(json, value, value.GetType());
    }

    private static InputSpecification ReadSpecification(JsonElement root, List<InputProblem> faults)
    {
        var id = "";
        var version = 0;
        var fields = new List<InputField>();
        var groups = new List<InputGroup>();
        if (root.ValueKind != JsonValueKind.Object)
        {
            faults.Add(new InputProblem("", "An input specification must be a JSON object."));
            return new InputSpecification(id, version, fields, [], faults, rulesChecked: false);
        }

        foreach (var property in root.EnumerateObject())
        {
            switch (property.Name)
            {
                case "id" when property.Value.ValueKind == JsonValueKind.String:
                    id = property.Value.GetString()!;
                    break;
                case "version" when property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var number):
                    version = number;
                    break;
                case "fields" when property.Value.ValueKind == JsonValueKind.Array:
                    fields.AddRange(property.Value.EnumerateArray().Select(f => ReadField(f, faults)).OfType<InputField>());
                    break;
                case "groups" when TryReadGroups(property.Value, groups):
                    break;
                default:
                    faults.Add(new InputProblem("", $"The input specification has an unknown or unreadable property '{property.Name}'."));
                    break;
            }
        }

        return new InputSpecification(id, version, fields, groups, faults, rulesChecked: false);
    }

    /// <summary>False when the groups have another shape, or a property this version does not know.</summary>
    internal static bool TryReadGroups(JsonElement json, List<InputGroup> groups)
    {
        if (json.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var item in json.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || Text(item, "title") is not { } title
                || !item.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Array
                || fields.EnumerateArray().Any(f => f.ValueKind != JsonValueKind.String)
                || (item.TryGetProperty("help", out var help) && help.ValueKind != JsonValueKind.String)
                || item.EnumerateObject().Any(p => p.Name is not ("title" or "help" or "fields")))
                return false;
            groups.Add(new InputGroup(title, fields.EnumerateArray().Select(f => f.GetString()!).ToList(), Text(item, "help")));
        }

        return true;
    }

    private static InputField? ReadField(JsonElement json, List<InputProblem> faults)
    {
        if (json.ValueKind != JsonValueKind.Object)
        {
            faults.Add(new InputProblem("", "Every input must be a JSON object."));
            return null;
        }

        var name = Text(json, "name") ?? "";
        if (!InputTypes.TryFromToken(Text(json, "type"), out var type))
        {
            faults.Add(new InputProblem(name, $"Input '{name}' has the type '{Text(json, "type")}', which Apperture does not know."));
            return null;
        }

        InputType? itemType = null;
        if (json.TryGetProperty("itemType", out var listed))
        {
            if (!InputTypes.TryFromToken(Text(listed), out var known))
            {
                faults.Add(new InputProblem(name, $"Input '{name}' is a list of the type '{Text(listed)}', which Apperture does not know."));
                return null;
            }

            itemType = known;
        }

        // The limits of a list are written as its values are.
        var limitType = itemType ?? type;
        JsonElement? structuredDefault = null;
        string? label = null, help = null, fromSetting = null, currency = null;
        int? decimals = null, minItems = null, maxItems = null;
        List<InputField> columns = [];
        bool required = false, platformSupplied = false;
        object? @default = null, min = null, max = null;
        int? minLength = null, maxLength = null;
        List<InputChoice> choices = [];

        foreach (var property in json.EnumerateObject())
        {
            var value = property.Value;
            var understood = property.Name switch
            {
                "name" or "type" or "itemType" => true,
                "label" => (label = Text(value)) is not null,
                "help" => (help = Text(value)) is not null,
                "required" => Flag(value, out required),
                "platformSupplied" => Flag(value, out platformSupplied),
                "fromSetting" => (fromSetting = Text(value)) is not null,
                "default" when type.IsStructured() => (structuredDefault = value) is not null,
                "default" => InputValueConverter.TryConvert(type, value, out @default, out _) && @default is not null,
                "min" => !limitType.IsStructured() && InputValueConverter.TryConvert(limitType, value, out min, out _) && min is not null,
                "max" => !limitType.IsStructured() && InputValueConverter.TryConvert(limitType, value, out max, out _) && max is not null,
                "minLength" => Whole(value, out minLength),
                "maxLength" => Whole(value, out maxLength),
                "currency" => (currency = Text(value)) is not null,
                "decimals" => Whole(value, out decimals),
                "minItems" => Whole(value, out minItems),
                "maxItems" => Whole(value, out maxItems),
                "columns" => Columns(value, columns, faults),
                "choices" => Choices(value, choices),
                _ => false,
            };
            if (!understood)
                faults.Add(new InputProblem(name, $"Input '{name}' has an unknown or unreadable property '{property.Name}'."));
        }

        var field = new InputField
        {
            Name = name,
            Type = type,
            Label = label,
            Help = help,
            Required = required,
            Default = @default,
            Min = min,
            Max = max,
            MinLength = minLength,
            MaxLength = maxLength,
            Choices = choices,
            PlatformSupplied = platformSupplied,
            FromSetting = fromSetting,
            Currency = currency,
            Decimals = decimals,
            ItemType = itemType,
            MinItems = minItems,
            MaxItems = maxItems,
            Columns = columns,
        };
        if (structuredDefault is not { } written)
            return field;

        // What is wrong with the values themselves is reported for the whole input. A default cannot be read by faulty rules.
        if (!InputSpecificationRules.CanReadValues(field))
            return field;

        // Read last, because it needs the columns and the type of the values.
        if (!field.TryReadValue(written, InputCheckOptions.AcceptedRun, out @default, out _) || @default is null)
            faults.Add(new InputProblem(name, $"Input '{name}' has an unknown or unreadable property 'default'."));
        return field with { Default = @default };
    }

    internal static string? Text(JsonElement json) => json.ValueKind == JsonValueKind.String ? json.GetString() : null;

    private static string? Text(JsonElement json, string name) => json.TryGetProperty(name, out var value) ? Text(value) : null;

    private static bool Flag(JsonElement json, out bool value)
    {
        value = json.ValueKind == JsonValueKind.True;
        return json.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }

    internal static bool Whole(JsonElement json, out int? value)
    {
        // 40.0 is a whole number in JSON too.
        value = json.ValueKind == JsonValueKind.Number && json.TryGetDecimal(out var number) && number == decimal.Truncate(number) && number is >= int.MinValue and <= int.MaxValue
            ? (int)number
            : null;
        return value is not null;
    }

    private static bool Columns(JsonElement json, List<InputField> columns, List<InputProblem> faults)
    {
        if (json.ValueKind != JsonValueKind.Array)
            return false;
        columns.AddRange(json.EnumerateArray().Select(c => ReadField(c, faults)).OfType<InputField>());
        return true;
    }

    internal static bool Choices(JsonElement json, List<InputChoice> choices)
    {
        if (json.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var item in json.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || Text(item, "value") is not { } value
                || (item.TryGetProperty("label", out var label) && label.ValueKind != JsonValueKind.String)
                || item.EnumerateObject().Any(p => p.Name is not ("value" or "label")))
                return false;
            choices.Add(new InputChoice(value, Text(item, "label")));
        }

        return true;
    }
}
