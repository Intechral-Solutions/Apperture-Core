namespace Apperture.Persistence.SqlServer;

public sealed class OperationRunEntity
{
    public string Id { get; set; } = "";
    public string WorkflowInstanceId { get; set; } = "";
    public string DefinitionId { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Why the run is held (see RunHoldReasonNames in Core.Domain.Workflow). Null unless <see cref="Status"/> is held.</summary>
    public string? HoldReason { get; set; }
    public string? CorrelationKey { get; set; }
    public string? RetryOfRunId { get; set; }

    /// <summary>Integration this workflow run belongs to, when known (Epic 54).</summary>
    public string? IntegrationId { get; set; }

    /// <summary>
    /// CTX-2: immutable ResourceContext snapshot resolved once at dispatch, before this row is
    /// written. Never re-derived from current Integration/Schedule ownership, even if that
    /// ownership later changes. Null for pre-CTX-2 rows and for legitimately contextless
    /// (System) runs. See <see cref="Apperture.Core.Domain.ResourceContexts.ResourceContext"/>
    /// for the current-ownership counterpart (<c>Integration.ResourceContextId</c>): that value
    /// is ownership, this one is history.
    /// </summary>
    public string? ResourceContextId { get; set; }

    /// <summary>
    /// Values: schedule, manual (see RunExecutionOriginNames in Core.Domain.Workflow); null for legacy rows (Epic 64).
    /// </summary>
    public string? ExecutionOrigin { get; set; }

    /// <summary>Module procedure that launched this run, when known (ADR-0029).</summary>
    public string? ProcedureId { get; set; }

    /// <summary>
    /// Captured output from the last step on successful terminal completion. Serialized JSON or null.
    /// </summary>
    public string? CapturedOutputJson { get; set; }

    /// <summary>
    /// Short human-readable summary when derivable (e.g. string return, or message property).
    /// </summary>
    public string? CapturedOutputSummary { get; set; }

    /// <summary>
    /// Capture status: none, empty, captured, truncated, unsupported. See ADR-0019.
    /// </summary>
    public string? CapturedOutputStatus { get; set; }

    /// <summary>
    /// Schema version for captured output envelope evolution.
    /// </summary>
    public int CapturedOutputVersion { get; set; }

    /// <summary>
    /// Operator display policy when the handler used <see cref="Apperture.Core.Application.Execution.OperatorRunOutput"/>:
    /// inline, summary_only, withheld; null for legacy/plain Epic-20 returns. See ADR-0020.
    /// </summary>
    public string? CapturedOutputDisplayPolicy { get; set; }

    /// <summary>
    /// Short operator-facing failure summary captured on terminal failure.
    /// </summary>
    public string? FailureSummary { get; set; }

    /// <summary>
    /// Operator-safe diagnostics JSON when failure diagnostics policy allows inline exposure.
    /// </summary>
    public string? FailureDiagnosticsJson { get; set; }

    /// <summary>
    /// Failure diagnostics availability: none, summary_only, captured, withheld, unsupported.
    /// </summary>
    public string? FailureDiagnosticsStatus { get; set; }

    /// <summary>
    /// Failure diagnostics envelope version.
    /// </summary>
    public int FailureDiagnosticsVersion { get; set; }

    /// <summary>
    /// Failure diagnostics display policy: inline, summary_only, withheld.
    /// </summary>
    public string? FailureDiagnosticsDisplayPolicy { get; set; }
}
