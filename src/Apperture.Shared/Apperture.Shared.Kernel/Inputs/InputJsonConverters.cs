using System.Text.Json;
using System.Text.Json.Serialization;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>Puts a specification into a larger JSON document in its saved form, so a form receives exactly what the server checks against.</summary>
public sealed class InputSpecificationJsonConverter : JsonConverter<InputSpecification>
{
    public override InputSpecification Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return InputSpecification.FromJson(document.RootElement.GetRawText());
    }

    public override void Write(Utf8JsonWriter writer, InputSpecification value, JsonSerializerOptions options) =>
        writer.WriteRawValue(value.ToJson());
}

/// <inheritdoc cref="InputSpecificationJsonConverter"/>
public sealed class InputFieldJsonConverter : JsonConverter<InputField>
{
    public override InputField Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return InputSpecificationJson.ReadOne(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, InputField value, JsonSerializerOptions options) =>
        InputSpecificationJson.WriteField(writer, value);
}
