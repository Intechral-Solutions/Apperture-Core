namespace Apperture.ControlPlane.Security;

/// <param name="DefaultJson">The value that is used when none is given: the integration's saved setting, or else the module's default.</param>
/// <param name="DefaultSource"><c>setting</c> or <c>default</c>. Null when nothing would be used.</param>
/// <param name="Problem">Why the saved setting cannot be used. A launch is refused until a value is given or the setting is corrected.</param>
public sealed record IntegrationProcedureParameterFieldDto(
    string Key,
    string Type,
    bool Required,
    IReadOnlyList<string>? AllowedValues,
    decimal? Min,
    decimal? Max,
    int? MaxLength,
    string? Help,
    string? Label,
    string? DefaultJson,
    string? DefaultSource = null,
    string? Problem = null);

public sealed record IntegrationProcedureSummaryDto(
    string Id,
    string DisplayName,
    string? Description,
    string? Category,
    string LaunchKind,
    string TargetDefinitionId,
    bool Launchable,
    IReadOnlyList<string> BlockedReasonCodes);

public sealed record IntegrationProcedureDetailDto(
    string Id,
    string DisplayName,
    string? Description,
    string? Category,
    string LaunchKind,
    string TargetDefinitionId,
    bool Launchable,
    IReadOnlyList<string> BlockedReasonCodes,
    IReadOnlyList<IntegrationProcedureParameterFieldDto> ParameterFields);

public sealed record IntegrationProcedureListResponse(
    bool IntegrationReady,
    IReadOnlyList<IntegrationProcedureSummaryDto> Procedures);

public sealed record IntegrationProcedureLaunchRequest(
    IReadOnlyDictionary<string, object?>? Parameters,
    string? IdempotencyKey,
    string? CorrelationId);

public sealed record IntegrationProcedureLaunchResponse(
    string RunId,
    string? WorkflowInstanceId,
    string? OperationInstanceId,
    string ExecutionDefinitionId,
    string Status,
    string LaunchKind);

/// <summary>
/// Integration-scoped procedure listing, detail, and launch (ADR-0029, Epic 56A semantics).
/// </summary>
public interface IIntegrationProcedureService
{
    ValueTask<IntegrationProcedureListResponse?> ListAvailableAsync(string integrationId, CancellationToken cancellationToken = default);

    ValueTask<IntegrationProcedureDetailDto?> GetProcedureAsync(string integrationId, string procedureId, CancellationToken cancellationToken = default);

    ValueTask<IntegrationProcedureLaunchOutcome> LaunchAsync(
        string integrationId,
        string procedureId,
        IntegrationProcedureLaunchRequest request,
        CancellationToken cancellationToken = default);
}
