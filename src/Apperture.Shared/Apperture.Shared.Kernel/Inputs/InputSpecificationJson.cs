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
    public static InputField ReadOne(JsonElement json)
    {
        var faults = new List<InputProblem>();
        var field = ReadField(json, faults);
        // The rules look at a whole specification, so the input is checked as the only one of its kind.
        new InputSpecification("input", 1, field is null ? [] : [field], faults).ThrowIfFaulty();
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
        if (root.ValueKind != JsonValueKind.Object)
        {
            faults.Add(new InputProblem("", "An input specification must be a JSON object."));
            return new InputSpecification(id, version, fields, faults);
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
                default:
                    faults.Add(new InputProblem("", $"The input specification has an unknown or unreadable property '{property.Name}'."));
                    break;
            }
        }

        return new InputSpecification(id, version, fields, faults);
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

        string? label = null, help = null, fromSetting = null;
        bool required = false, platformSupplied = false;
        object? @default = null, min = null, max = null;
        int? minLength = null, maxLength = null;
        List<InputChoice> choices = [];

        foreach (var property in json.EnumerateObject())
        {
            var value = property.Value;
            var understood = property.Name switch
            {
                "name" or "type" => true,
                "label" => (label = Text(value)) is not null,
                "help" => (help = Text(value)) is not null,
                "required" => Flag(value, out required),
                "platformSupplied" => Flag(value, out platformSupplied),
                "fromSetting" => (fromSetting = Text(value)) is not null,
                "default" => InputValueConverter.TryConvert(type, value, out @default, out _) && @default is not null,
                "min" => InputValueConverter.TryConvert(type, value, out min, out _) && min is not null,
                "max" => InputValueConverter.TryConvert(type, value, out max, out _) && max is not null,
                "minLength" => Whole(value, out minLength),
                "maxLength" => Whole(value, out maxLength),
                "choices" => Choices(value, choices),
                _ => false,
            };
            if (!understood)
                faults.Add(new InputProblem(name, $"Input '{name}' has an unknown or unreadable property '{property.Name}'."));
        }

        return new InputField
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
        };
    }

    private static string? Text(JsonElement json) => json.ValueKind == JsonValueKind.String ? json.GetString() : null;

    private static string? Text(JsonElement json, string name) => json.TryGetProperty(name, out var value) ? Text(value) : null;

    private static bool Flag(JsonElement json, out bool value)
    {
        value = json.ValueKind == JsonValueKind.True;
        return json.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }

    private static bool Whole(JsonElement json, out int? value)
    {
        value = json.ValueKind == JsonValueKind.Number && json.TryGetInt32(out var number) ? number : null;
        return value is not null;
    }

    private static bool Choices(JsonElement json, List<InputChoice> choices)
    {
        if (json.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var item in json.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || Text(item, "value") is not { } value
                || item.EnumerateObject().Any(p => p.Name is not ("value" or "label")))
                return false;
            choices.Add(new InputChoice(value, Text(item, "label")));
        }

        return true;
    }
}
