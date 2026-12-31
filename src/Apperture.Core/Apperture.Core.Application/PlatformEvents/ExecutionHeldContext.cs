namespace Apperture.Core.Application.PlatformEvents;

/// <summary>The facts of a run that waits for an operator to decide about an interrupted step.</summary>
/// <param name="Attempt">The step's latest attempt. One run can be held several times, and each time is an event of its own.</param>
/// <param name="HoldReason">See RunHoldReasonNames in Core.Domain.Workflow.</param>
public sealed record ExecutionHeldContext(
    string RunId,
    string ExecutionKind,
    string DefinitionId,
    string StepName,
    int Attempt,
    string HoldReason,
    DateTimeOffset HeldAtUtc,
    string? IntegrationId,
    string? ModuleId,
    string? ProcedureId,
    string? ScheduleId,
    string? CorrelationId,
    string? CausationId,
    string? ResourceContextId);
