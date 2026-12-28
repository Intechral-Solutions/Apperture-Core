using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Procedures;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Core.Application.Services;

/// <summary>
/// Finds the description that applies to a start. The launch check, a retry and the worker all ask here, so a value is read by
/// the same description that accepted it.
/// </summary>
public static class LaunchInputs
{
    /// <summary>
    /// The inputs of the named procedure. Null when no procedure is named, or the name does not belong to this workflow: the
    /// workflow itself declares no inputs, and guessing a procedure could read values wrongly.
    /// </summary>
    public static async ValueTask<InputSpecification?> ForWorkflowAsync(
        IProcedureRegistryService? procedures,
        string workflowDefinitionId,
        string? procedureId,
        CancellationToken cancellationToken = default) =>
        (await FindAsync(procedures, ProcedureLaunchKind.Workflow, workflowDefinitionId, procedureId, cancellationToken).ConfigureAwait(false))?.Inputs;

    /// <summary>The inputs of the named procedure, or else those the operation itself declares.</summary>
    public static async ValueTask<InputSpecification?> ForOperationAsync(
        IProcedureRegistryService? procedures,
        OperationDefinition operation,
        string? procedureId,
        CancellationToken cancellationToken = default) =>
        (await FindAsync(procedures, ProcedureLaunchKind.Operation, operation.Id.Value, procedureId, cancellationToken).ConfigureAwait(false))?.Inputs
        ?? operation.Inputs;

    /// <summary>The inputs a launch of this procedure asks for: its own, or else those of the operation it starts.</summary>
    public static async ValueTask<InputSpecification?> ForProcedureAsync(
        ProcedureDefinition procedure,
        IOperationRegistryService operations,
        CancellationToken cancellationToken = default)
    {
        if (procedure.Inputs is not null || procedure.LaunchKind != ProcedureLaunchKind.Operation)
            return procedure.Inputs;

        var operation = await operations.GetOperationAsync(new OperationId(procedure.TargetDefinitionId), cancellationToken).ConfigureAwait(false);
        return operation?.Inputs;
    }

    /// <summary>
    /// The named procedure, or null when no procedure of that name starts this target. Names must match exactly, capitals included.
    /// </summary>
    public static async ValueTask<ProcedureDefinition?> FindAsync(
        IProcedureRegistryService? procedures,
        ProcedureLaunchKind kind,
        string targetDefinitionId,
        string? procedureId,
        CancellationToken cancellationToken)
    {
        if (procedures is null || string.IsNullOrWhiteSpace(procedureId))
            return null;

        var procedure = await procedures.GetProcedureAsync(procedureId, cancellationToken).ConfigureAwait(false);
        return procedure is not null
            && procedure.LaunchKind == kind
            && string.Equals(procedure.TargetDefinitionId, targetDefinitionId, StringComparison.Ordinal)
                ? procedure
                : null;
    }
}
