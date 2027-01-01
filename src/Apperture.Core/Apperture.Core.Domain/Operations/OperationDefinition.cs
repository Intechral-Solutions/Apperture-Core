using Apperture.Core.Domain.Workflow;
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

    /// <summary>
    /// The operation may run again after an interruption, because doing its work twice has the same result as doing it once. Otherwise the run
    /// is held until an operator decides.
    /// </summary>
    public bool SafeToRepeat { get; init; }

    /// <summary>
    /// How often the operation runs again by itself when it is safe to repeat, from 1 to <see cref="StepRepeats.Max"/>. Null for
    /// <see cref="StepRepeats.Default"/>.
    /// </summary>
    public int? RepeatLimit { get; init; }
}
