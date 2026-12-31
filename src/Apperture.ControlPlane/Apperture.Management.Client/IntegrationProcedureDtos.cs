using System.Text.Json;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Management.Client;

/// <summary>What is used for an input when nobody enters a value.</summary>
/// <param name="Value">The integration's saved setting, or else the module's default. Null when there is neither.</param>
/// <param name="Source"><c>setting</c> or <c>default</c>. Null when nothing would be used.</param>
/// <param name="Problem">Why the saved setting cannot be used. A launch is refused until a value is given or the setting is corrected.</param>
public sealed record InputStartingValueDto(JsonElement? Value, string? Source = null, string? Problem = null);

/// <summary>Epic 56A: server-owned launchability; <see cref="BlockedReasonCodes"/> empty when <see cref="Launchable"/>.</summary>
public sealed record IntegrationProcedureItemDto(
    string Id,
    string DisplayName,
    string? Description,
    string? Category,
    string LaunchKind,
    string TargetDefinitionId,
    bool Launchable,
    IReadOnlyList<string> BlockedReasonCodes);

public sealed record IntegrationProcedureListDto(bool IntegrationReady, IReadOnlyList<IntegrationProcedureItemDto> Procedures);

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

public sealed record IntegrationProcedureLaunchResultDto(
    string RunId,
    string? WorkflowInstanceId,
    string? OperationInstanceId,
    string ExecutionDefinitionId,
    string Status,
    string LaunchKind);

/// <summary>Outcome of procedure launch including API error body when unsuccessful (Epic 56A).</summary>
public sealed record IntegrationProcedureLaunchClientResult(
    bool Succeeded,
    IntegrationProcedureLaunchResultDto? Result,
    int StatusCode,
    string? ErrorCode,
    string? ErrorMessage);
