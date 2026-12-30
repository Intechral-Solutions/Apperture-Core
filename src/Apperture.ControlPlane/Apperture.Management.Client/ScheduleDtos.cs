using Apperture.Core.Domain.ResourceContexts;

namespace Apperture.Management.Client;

/// <summary>Epic 50 / SWM-3: Create schedule for Integration. Null/blank TimeZone → platform Scheduling.DefaultTimeZoneId.</summary>
public sealed record CreateIntegrationScheduleRequest(
    string Name,
    string RecurrenceExpression,
    string? TimeZone = null,
    bool Enabled = true,
    int? TargetJobType = 0,
    string? TargetJobConfiguration = null,
    string? ExecutionPolicyRef = null,
    string? RuntimePlaneId = "local",
    string? ProcedureId = null,
    IReadOnlyDictionary<string, object?>? Inputs = null);

/// <summary>Epic 38 / SWM-3: Create schedule request. Null/blank TimeZone → platform Scheduling.DefaultTimeZoneId.</summary>
public sealed record CreateScheduleRequest(
    string Name,
    string RecurrenceExpression,
    string? TimeZone = null,
    bool Enabled = true,
    int? TargetJobType = 0,
    string? TargetJobConfiguration = null,
    string? ExecutionPolicyRef = null,
    string? RuntimePlaneId = "local",
    string? IntegrationId = null,
    string? ProcedureId = null,
    IReadOnlyDictionary<string, object?>? Inputs = null);

/// <summary>Epic 38: Update schedule request. Shape matches API UpdateScheduleRequestBody.</summary>
public sealed record UpdateScheduleRequest(
    string? Name = null,
    string? RecurrenceExpression = null,
    string? TimeZone = null,
    bool? Enabled = null,
    string? ProcedureId = null,
    IReadOnlyDictionary<string, object?>? Inputs = null);

/// <summary>Epic 38: Thrown when schedule create/update returns 400 with validation errors.</summary>
public sealed class ScheduleValidationException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public ScheduleValidationException(IReadOnlyList<string> errors)
        : base($"Schedule validation failed: {string.Join("; ", errors)}")
    {
        Errors = errors;
    }
}

public sealed record ScheduleCapabilitiesDto(bool CanManage);

/// <summary>SWM-10: stable schedule status reason (code + operator message).</summary>
public sealed record ScheduleStatusReasonDto(string Code, string Message);

public sealed record ScheduleDto(
    string Id,
    string Name,
    string RecurrenceExpression,
    string TimeZone,
    bool Enabled,
    int TargetJobType,
    string? TargetJobConfiguration,
    int Version,
    string? IntegrationId = null,
    DateTimeOffset? NextFireUtc = null,
    string? ScheduleTimeZoneId = null,
    string? HealthStatus = null,
    IReadOnlyList<ScheduleStatusReasonDto>? StatusReasons = null,
    /// <summary>CTX-1: Schedule's current owning ResourceContext. Backfilled here — the API has
    /// exposed this since CTX-1 but this client-side DTO was silently dropping it.</summary>
    string? ResourceContextId = null,
    string? ProcedureId = null);

/// <summary>
/// Schedule with execution state for operator visibility. Epic 28, Epic 36 (claim visibility).
/// Claim fields: populated only when a schedule run is <strong>in progress</strong> for this plane's assignment; absent once completed.
/// SWM-10: additive next-fire / readiness projection fields (compute-only, not persisted).
/// <see cref="ClaimResourceContextId"/>: CTX-2 historical snapshot from that same in-progress ScheduleRun —
/// do not confuse with <see cref="ResourceContextId"/> above, which is the Schedule's current ownership (CTX-1).
/// </summary>
public sealed record ScheduleDetailDto(
    string Id,
    string Name,
    string RecurrenceExpression,
    string TimeZone,
    bool Enabled,
    int TargetJobType,
    string? TargetJobConfiguration,
    int Version,
    DateTimeOffset? LastAttemptedUtc,
    string? LastOutcome,
    string? LastOutcomeReason,
    DateTimeOffset? LastSuccessfulDispatchUtc,
    string? ClaimedByHostId = null,
    DateTimeOffset? ClaimedAtUtc = null,
    bool? IsClaimStale = null,
    string? IntegrationId = null,
    string? RuntimePlaneId = null,
    DateTimeOffset? NextFireUtc = null,
    string? ScheduleTimeZoneId = null,
    string? HealthStatus = null,
    IReadOnlyList<ScheduleStatusReasonDto>? StatusReasons = null,
    /// <summary>CTX-1: Schedule's current owning ResourceContext id. Backfilled here — the API has
    /// exposed this since CTX-1 but this client-side DTO was silently dropping it.</summary>
    string? ResourceContextId = null,
    /// <summary>CTX-1: compact ResourceContext reference (id/name/slug). Backfilled here alongside
    /// <see cref="ResourceContextId"/> above.</summary>
    ResourceContextRef? ResourceContext = null,
    /// <summary>CTX-2: historical ResourceContext snapshot from the active in-progress ScheduleRun this
    /// claim belongs to. Distinct from <see cref="ResourceContextId"/> above (current ownership, CTX-1).
    /// Null whenever no in-progress claim exists.</summary>
    string? ClaimResourceContextId = null,
    /// <summary>INP-1.2: the procedure this schedule starts. Null for a schedule from before it was recorded.</summary>
    string? ProcedureId = null,
    /// <summary>INP-1.2: what was entered for the procedure's inputs. A value from a setting or a default is not listed.</summary>
    IReadOnlyDictionary<string, System.Text.Json.JsonElement>? Inputs = null);
