using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ControlPlane.Security;

/// <summary>What is used for an input when nobody enters a value.</summary>
/// <param name="Value">The integration's saved setting, or else the module's default. Null when there is neither.</param>
/// <param name="Source"><c>setting</c> or <c>default</c>. Null when nothing would be used.</param>
/// <param name="Problem">Why the saved setting cannot be used. A launch is refused until a value is given or the setting is corrected.</param>
public sealed record InputStartingValueDto(object? Value, string? Source = null, string? Problem = null);

public sealed record IntegrationProcedureSummaryDto(
    string Id,
    string DisplayName,
    string? Description,
    string? Category,
    string LaunchKind,
    string TargetDefinitionId,
    bool Launchable,
    IReadOnlyList<string> BlockedReasonCodes);

/// <param name="Inputs">What a person can fill in, exactly as the server checks it. Null when the procedure asks for nothing.</param>
public sealed record IntegrationProcedureDetailDto(
    string Id,
    string DisplayName,
    string? Description,
    string? Category,
    string LaunchKind,
    string TargetDefinitionId,
    bool Launchable,
    IReadOnlyList<string> BlockedReasonCodes,
    InputSpecification? Inputs,
    IReadOnlyDictionary<string, InputStartingValueDto> StartingValues);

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
