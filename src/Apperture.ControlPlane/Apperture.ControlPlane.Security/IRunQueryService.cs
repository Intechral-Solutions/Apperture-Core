using Apperture.RuntimePlane.Abstractions;

namespace Apperture.ControlPlane.Security;

public interface IRunQueryService
{
    ValueTask<IReadOnlyList<RunSummaryDto>> ListRunsAsync(RunQueryFilter? filter = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Epic 62: aggregates authorized run evidence for fleet operational attention.
    /// Only runs the caller may read are counted. Iterates newest-first within <paramref name="maxRows"/> cap.
    /// </summary>
    ValueTask<IReadOnlyDictionary<string, FleetOperationalRunSignals>> GetFleetOperationalRunSignalsAsync(
        IReadOnlyList<string> integrationIds,
        DateTimeOffset sinceUtc,
        int maxRows,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Epic 64: per integration, newest schedule-origin run in the window that passes read authorization (explicit <c>ExecutionOrigin</c> or legacy <c>schedule:</c> correlation).
    /// </summary>
    ValueTask<IReadOnlyDictionary<string, FleetScheduleOriginRunEvidence>> GetLatestAuthorizedScheduleOriginRunsAsync(
        IReadOnlyList<string> integrationIds,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Epic 67: bounded list of authorized schedule-origin runs in <paramref name="sinceUtc"/>..now window.
    /// Used by schedule diagnostics to build an evidence timeline; does not change Epic 64 satisfaction semantics.
    /// </summary>
    ValueTask<IReadOnlyDictionary<string, IReadOnlyList<FleetScheduleOriginRunEvidence>>> GetAuthorizedScheduleOriginRunsAsync(
        IReadOnlyList<string> integrationIds,
        DateTimeOffset sinceUtc,
        int maxRunsPerIntegration,
        CancellationToken cancellationToken = default);

    ValueTask<RunDetailDto?> GetRunAsync(OperationRunId id, CancellationToken cancellationToken = default);
}

/// <summary>
/// Epic 62: per-integration signals from persisted runs (authorized subset only).
/// </summary>
public sealed record FleetOperationalRunSignals(
    int RecentAuthorizedFailedRunCount,
    string? MostRecentFailedRunId,
    DateTimeOffset? MostRecentFailedRunAt,
    string? LatestAuthorizedRunId,
    string? LatestAuthorizedRunStatus,
    DateTimeOffset? LatestAuthorizedRunAt);

/// <summary>Epic 64: latest authorized schedule-origin run in the fleet lookback window.</summary>
public sealed record FleetScheduleOriginRunEvidence(string? AuthorizedRunId, DateTimeOffset? AuthorizedRunAt);

/// <param name="Take">
/// When set, caps rows after SQL filters and ordering and <b>before</b> per-run authorization.
/// The returned list may be shorter if many rows are unauthorized.
/// </param>
public sealed record RunQueryFilter(
    string? ExecutionKind = null,
    string? OperationDefinitionId = null,
    string? Status = null,
    DateTimeOffset? CreatedFrom = null,
    DateTimeOffset? CreatedTo = null,
    string? ModuleId = null,
    string? CorrelationKey = null,
    string? IntegrationId = null,
    int? Take = null,
    string? ResourceContextId = null,
    bool ResourceContextIdIsNull = false);

public sealed record RunSummaryDto(
    string RunId,
    string ExecutionInstanceId,
    string ExecutionDefinitionId,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    string? CorrelationKey,
    string? RetryOfRunId,
    string ExecutionKind = "workflow",
    string? IntegrationId = null,
    string? ProcedureId = null,
    string? ExecutionOrigin = null,
    string? ResourceContextId = null);

/// <summary>
/// Operator hint for cross-navigation from run forensics. Epic 35.
/// <see cref="Kind"/> is a stable token (audit, module, schedule, blocked_work, runtime_health).
/// <see cref="TargetId"/> is optional (e.g. run id for audit, module id, schedule id); when null, UI should not render a link.
/// </summary>
public sealed record RunInvestigationHintDto(string Kind, string? TargetId);

/// <summary>
/// Run investigation projection from persisted data and platform conventions. Epic 35.
/// All fields reflect backend truth; none are fabricated. See field provenance below.
/// </summary>
/// <param name="ModuleId">Derived: resolved from workflow/operation definition via registry. Null when resolution fails or definition unknown.</param>
/// <param name="OriginKind">Derived: classified from RetryOfRunId, start idempotency pattern, or hasStartRequest. One of: unknown, manual, scheduled, retry.</param>
/// <param name="OriginDetail">Derived: human-readable explanation of how OriginKind was determined. Never claims certainty when evidence is insufficient.</param>
/// <param name="ScheduleId">Inferred: parsed from start IdempotencyKey when it matches platform convention schedule:{id}:{ISO}. Null otherwise. Not a persisted FK.</param>
/// <param name="ScheduleFireTimeUtc">Inferred: parsed from IdempotencyKey when ScheduleId is present. Null otherwise.</param>
/// <param name="RetriedByRunIds">Direct: run IDs where RetryOfRunId equals this run. Query on OperationRuns; limit 20.</param>
/// <param name="ModuleExecutableNow">Current snapshot: from IRuntimeModuleCompositionQueryService. Reflects now, not run start. Null when ModuleId unknown.</param>
/// <param name="ModuleExecutionHint">Current snapshot: one-line hint from composition. Null when ModuleId unknown or no hint.</param>
/// <param name="InvestigationHints">Derived: structured hints (kind + optional targetId) for audit, module, schedule, blocked_work, runtime_health. IDs only; UI builds routes.</param>
public sealed record RunForensicContextDto(
    string? ModuleId,
    string OriginKind,
    string OriginDetail,
    string? ScheduleId,
    DateTimeOffset? ScheduleFireTimeUtc,
    IReadOnlyList<string> RetriedByRunIds,
    bool? ModuleExecutableNow,
    string? ModuleExecutionHint,
    IReadOnlyList<RunInvestigationHintDto> InvestigationHints);

/// <param name="CurrentStepName">
/// Same field as <see cref="WorkflowInstanceEntity.CurrentStepName"/>: when <paramref name="Status"/> is <c>parked</c>, this is the next step to run after resume; when <c>running</c>, reflects current step progression.
/// </param>
/// <param name="StartParametersJson">
/// Full JSON persisted on the workflow/operation start request after launch validation (see ADR-0031). No field-level redaction; authorized run readers see the stored blob as-is.
/// </param>
/// <param name="IntegrationId">Integration from which this run was started when known (procedure launches and integration-scoped starts; ADR-0031).</param>
/// <param name="ProcedureId">Module procedure id when this run was started via the procedures API; null for direct starts (ADR-0031).</param>
/// <param name="Inputs">Each value of <paramref name="StartParametersJson"/> with its label and where it came from. Null when there are none.</param>
public sealed record RunDetailDto(
    string RunId,
    string ExecutionInstanceId,
    string ExecutionDefinitionId,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    string? CorrelationKey,
    string? RetryOfRunId,
    string? CurrentStepName,
    RunResultDto? Result,
    RunErrorDto? Error,
    IReadOnlyList<RunLifecycleEventDto> LifecycleEvents,
    IReadOnlyList<RunStepInstanceDto> StepInstances,
    IReadOnlyList<RunControlRequestDto> ControlRequests,
    string? StartIdempotencyKey,
    string? StartCorrelationId,
    string? StartParametersJson,
    DateTimeOffset? StartRequestedAt,
    string? StartClaimedBy,
    DateTimeOffset? StartClaimedAt,
    string ExecutionKind = "workflow",
    RunForensicContextDto? ForensicContext = null,
    string? IntegrationId = null,
    string? ProcedureId = null,
    RunOperationItemizationSummaryDto? OperationItemization = null,
    string? ResourceContextId = null,
    IReadOnlyList<RunInputDto>? Inputs = null,
    RunHoldDto? Hold = null);

/// <summary>Why a held run waits, and what an operator decides about.</summary>
/// <param name="Attempt">Send it back with the decision, so that a decision about an older attempt is refused.</param>
/// <param name="Reason">See RunHoldReasonNames.</param>
/// <param name="Message">The reason in words.</param>
/// <param name="StepMessage">What is known about how the attempt ended. For an unknown outcome this is the step's own message.</param>
public sealed record RunHoldDto(string StepName, int Attempt, string? Reason, string Message, string? StepMessage);

/// <summary>One value that a run was started with.</summary>
/// <param name="Name">The name the value is saved under.</param>
/// <param name="Label">What the form calls it. The name again when no procedure of today describes it.</param>
/// <param name="Value">The value as text.</param>
/// <param name="Source">One of <c>entered</c>, <c>schedule</c>, <c>setting</c>, <c>default</c>, <c>apperture</c>. Null when it was not saved.</param>
public sealed record RunInputDto(string Name, string Label, string Value, string? Source);

/// <summary>
/// Terminal run result projection for <c>GET /runs/{id}</c>. <see cref="Outcome"/> is derived from lifecycle status.
/// <see cref="Summary"/> uses persisted captured-output summary when the run succeeded and that summary is non-empty; otherwise a standard phrase for the outcome.
/// <see cref="OutputDisplayPolicy"/> is set when the handler used <c>OperatorRunOutput</c> (ADR-0020); null means legacy Epic-20 plain return (implicit inline).
/// Failure diagnostics are exposed separately via <see cref="DiagnosticsAvailability"/>/<see cref="DiagnosticsDisplayPolicy"/> and optional inline <see cref="DiagnosticsJson"/>.
/// </summary>
public sealed record RunResultDto(
    string Outcome,
    string Summary,
    string? PayloadJson,
    string? DiagnosticsJson,
    string? OutputAvailability = null,
    string? OutputDisplayPolicy = null,
    string? DiagnosticsAvailability = null,
    string? DiagnosticsDisplayPolicy = null);

public sealed record RunErrorDto(
    string Category,
    string Message,
    string? Code,
    string? DetailsJson);

public sealed record RunLifecycleEventDto(
    int Id,
    string EventType,
    string? FromStatus,
    string? ToStatus,
    DateTimeOffset OccurredAt,
    string? RelatedRunId,
    string? StepName,
    string? DetailsJson);

/// <param name="Decision">What an operator decided about this interrupted attempt: <c>repeat</c> or <c>done</c>.</param>
/// <param name="Summary">The short summary of what the step returned, when it may be shown.</param>
public sealed record RunStepInstanceDto(
    string StepName,
    int Attempt,
    string Status,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    string? Error,
    string? Decision = null,
    string? DecidedBy = null,
    string? Summary = null);

public sealed record RunControlRequestDto(
    long Id,
    string ControlKind,
    string Status,
    DateTimeOffset RequestedAt,
    string? RequestedBy,
    DateTimeOffset? AppliedAt,
    string? AppliedBy,
    string? LastError);

