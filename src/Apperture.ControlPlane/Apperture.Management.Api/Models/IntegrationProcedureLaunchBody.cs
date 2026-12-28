using System.Text.Json;

namespace Apperture.Management.Api.Models;

/// <summary>
/// JSON body for procedure launch. Uses <see cref="JsonElement"/> for parameters so primitive values deserialize reliably (Epic 56A).
/// </summary>
public sealed class IntegrationProcedureLaunchBody
{
    public JsonElement? Parameters { get; init; }

    public string? IdempotencyKey { get; init; }

    public string? CorrelationId { get; init; }

    /// <summary>
    /// The values by name, each still as JSON, so that nothing is rounded or guessed before the declared type is known. False
    /// when the body holds something other than an object.
    /// </summary>
    public static bool TryReadParameters(JsonElement? parameters, out IReadOnlyDictionary<string, object?>? values)
    {
        values = null;
        if (parameters is not { } json || json.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return true;
        if (json.ValueKind != JsonValueKind.Object)
            return false;

        var read = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in json.EnumerateObject())
            read[property.Name] = property.Value.Clone();
        values = read;
        return true;
    }
}
