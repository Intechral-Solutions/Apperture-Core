using System.Text.Json;

namespace Apperture.Core.Domain.Scheduling;

/// <summary>
/// Discriminated target payload for schedule dispatch.
/// </summary>
public sealed record ScheduledTarget(
    ScheduledJobType JobType,
    string? JobConfiguration)
{
    /// <summary>The workflow or operation that is started. Null when the configuration does not name one.</summary>
    public string? DefinitionId
    {
        get
        {
            if (KeyOf(JobType) is not { } key || string.IsNullOrWhiteSpace(JobConfiguration))
                return null;
            try
            {
                using var document = JsonDocument.Parse(JobConfiguration);
                return document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty(key, out var value)
                    && value.ValueKind == JsonValueKind.String
                    && value.GetString() is { Length: > 0 } id
                        ? id
                        : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    public static ScheduledTarget For(ScheduledJobType jobType, string definitionId) =>
        new(
            jobType,
            JsonSerializer.Serialize(new Dictionary<string, string>
            {
                [KeyOf(jobType) ?? throw new ArgumentOutOfRangeException(nameof(jobType), jobType, "Only a workflow or an operation can be scheduled.")] = definitionId,
            }));

    private static string? KeyOf(ScheduledJobType jobType) =>
        jobType switch
        {
            ScheduledJobType.WorkflowExecution => "workflowDefinitionId",
            ScheduledJobType.ModuleOperationExecution => "operationDefinitionId",
            _ => null,
        };
}
