using Apperture.Core.Domain.Operations;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ControlPlane.Security;

public interface IOperationDefinitionQueryService
{
    ValueTask<IReadOnlyList<OperationDefinitionDto>> ListAsync(CancellationToken cancellationToken = default);
    ValueTask<OperationDefinitionDto?> GetAsync(OperationId operationDefinitionId, CancellationToken cancellationToken = default);
}

public sealed record OperationDefinitionDto(
    string OperationDefinitionId,
    string? ModuleId,
    string InvariantName,
    string DisplayName,
    string? Description,
    string Category,
    bool CanStart,
    InputSpecification? Inputs);
