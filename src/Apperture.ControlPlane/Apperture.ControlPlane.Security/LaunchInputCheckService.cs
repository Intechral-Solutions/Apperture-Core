using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Procedures;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ControlPlane.Security;

/// <summary>Checks launch values against what the target declares, before a run exists.</summary>
public interface ILaunchInputCheckService
{
    /// <summary>Checks values for a workflow start. Without a description that applies, the values are returned as they are.</summary>
    ValueTask<InputCheckResult> CheckWorkflowAsync(
        string workflowDefinitionId,
        string? procedureId,
        IReadOnlyDictionary<string, object?>? values,
        InputCheckOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>Checks values for an operation start. Without a description that applies, the values are returned as they are.</summary>
    ValueTask<InputCheckResult> CheckOperationAsync(
        string operationDefinitionId,
        string? procedureId,
        IReadOnlyDictionary<string, object?>? values,
        InputCheckOptions options,
        CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <remarks>
/// A launch that names a procedure must name one that starts the target. A launch without a description that applies still may
/// not give values that Apperture sets, such as the link from a retry to its original item.
/// </remarks>
public sealed class LaunchInputCheckService(IProcedureRegistryService procedures, IOperationRegistryService operations) : ILaunchInputCheckService
{
    public async ValueTask<InputCheckResult> CheckWorkflowAsync(
        string workflowDefinitionId,
        string? procedureId,
        IReadOnlyDictionary<string, object?>? values,
        InputCheckOptions options,
        CancellationToken cancellationToken = default) =>
        await CheckAsync(
            ProcedureLaunchKind.Workflow,
            workflowDefinitionId,
            procedureId,
            await LaunchInputs.ForWorkflowAsync(procedures, workflowDefinitionId, procedureId, cancellationToken).ConfigureAwait(false),
            values,
            options,
            cancellationToken).ConfigureAwait(false);

    public async ValueTask<InputCheckResult> CheckOperationAsync(
        string operationDefinitionId,
        string? procedureId,
        IReadOnlyDictionary<string, object?>? values,
        InputCheckOptions options,
        CancellationToken cancellationToken = default)
    {
        var operation = await operations.GetOperationAsync(new OperationId(operationDefinitionId), cancellationToken).ConfigureAwait(false);
        var inputs = operation is null
            ? null
            : await LaunchInputs.ForOperationAsync(procedures, operation, procedureId, cancellationToken).ConfigureAwait(false);
        return await CheckAsync(ProcedureLaunchKind.Operation, operationDefinitionId, procedureId, inputs, values, options, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<InputCheckResult> CheckAsync(
        ProcedureLaunchKind kind,
        string targetDefinitionId,
        string? procedureId,
        InputSpecification? inputs,
        IReadOnlyDictionary<string, object?>? values,
        InputCheckOptions options,
        CancellationToken cancellationToken)
    {
        // Only a launch is held to this. Saved runs and item retries may carry the name of a procedure that has since gone, or
        // that started the original run, and they could always be repeated.
        var launch = options.RefusePlatformSupplied;
        if (launch && !string.IsNullOrWhiteSpace(procedureId)
            && await LaunchInputs.FindAsync(procedures, kind, targetDefinitionId, procedureId, cancellationToken).ConfigureAwait(false) is null)
        {
            return new InputCheckResult(
                new Dictionary<string, object?>(),
                [new InputProblem("", $"Procedure '{procedureId}' does not start '{targetDefinitionId}'.")]);
        }

        if (inputs is not null)
            return inputs.Check(values, options);

        values ??= new Dictionary<string, object?>();
        if (!launch || values.Count == 0)
            return new InputCheckResult(values, []);

        var setByApperture = (await procedures.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(p => p.LaunchKind == kind && string.Equals(p.TargetDefinitionId, targetDefinitionId, StringComparison.Ordinal))
            .SelectMany(p => p.Inputs?.Fields ?? [])
            .Where(f => f.PlatformSupplied)
            .Select(f => f.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new InputCheckResult(values, values.Keys.Where(setByApperture.Contains).Select(InputProblem.SetByApperture).ToList());
    }
}
