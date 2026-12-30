using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Core.Domain.Operations;

/// <summary>
/// Platform or module-defined executable operation (procedure/workflow). Entity.
/// </summary>
public sealed record OperationDefinition(
    OperationId Id,
    string Name,
    string? ModuleId,
    OperationCategory Category,
    InputSpecification? Inputs,
    IReadOnlyList<PermissionDescriptor> RequiredPermissions)
{
    /// <summary>
    /// How long the operation may run. Null for the worker's default. An operator can set another limit for an integration.
    /// </summary>
    public TimeSpan? TimeLimit { get; init; }
}
