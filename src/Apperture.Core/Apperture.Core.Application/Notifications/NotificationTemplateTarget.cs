using System.Text.Json;
using System.Text.Json.Serialization;
using Apperture.Core.Domain.Navigation;
using Apperture.Core.Domain.Notifications;

namespace Apperture.Core.Application.Notifications;

/// <summary>What the notification opens: one of <see cref="NotificationTargetSources"/>, and optionally one of its views.</summary>
public sealed record NotificationTemplateTarget(
    [property: JsonPropertyName("source")] string? Source,
    [property: JsonPropertyName("view"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? View = null)
{
    /// <summary>Properties a target does not have, kept so that validation can refuse them.</summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>The item to open, or null when the event did not supply its id.</summary>
    public ItemLink? Resolve(string? runId, string? integrationId, string? scheduleId)
    {
        var id = Source switch
        {
            NotificationTargetSources.Run => runId,
            NotificationTargetSources.Integration => integrationId,
            NotificationTargetSources.Schedule => scheduleId,
            _ => null,
        };

        return ItemLink.TryCreate(Source, id, View, out var link) ? link : null;
    }
}
