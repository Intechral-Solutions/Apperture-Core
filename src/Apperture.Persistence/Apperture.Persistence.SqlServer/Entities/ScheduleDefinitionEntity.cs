namespace Apperture.Persistence.SqlServer;

/// <summary>
/// Persisted schedule definition. Epic 28.
/// </summary>
public sealed class ScheduleDefinitionEntity
{
    public string Id { get; set; } = "";
    public string? IntegrationId { get; set; }

    /// <summary>
    /// Owning ResourceContext. Required; direct rather than derived because standalone schedules are
    /// legal and have no Integration to derive from.
    /// </summary>
    public string ResourceContextId { get; set; } = "";
    public string Name { get; set; } = "";
    public string RecurrenceExpression { get; set; } = "";
    public string TimeZone { get; set; } = "";
    public bool Enabled { get; set; }
    public int TargetJobType { get; set; }
    public string? TargetJobConfigurationJson { get; set; }
    public string? ExecutionPolicyRef { get; set; }

    /// <summary>INP-1.2: the procedure the schedule starts. Null for a schedule from before it was recorded.</summary>
    public string? ProcedureId { get; set; }

    /// <summary>INP-1.2: what was entered for the procedure's inputs. Null when nothing was.</summary>
    public string? InputsJson { get; set; }

    public int Version { get; set; }

    /// <summary>Epic 66: last transition to enabled or create-as-enabled.</summary>
    public DateTimeOffset? LastScheduleEnabledAtUtc { get; set; }

    /// <summary>Epic 66: last transition to disabled.</summary>
    public DateTimeOffset? LastScheduleDisabledAtUtc { get; set; }

    /// <summary>Epic 66: last material change to cron or timezone.</summary>
    public DateTimeOffset? MaterialScheduleSemanticsChangedAtUtc { get; set; }
}
