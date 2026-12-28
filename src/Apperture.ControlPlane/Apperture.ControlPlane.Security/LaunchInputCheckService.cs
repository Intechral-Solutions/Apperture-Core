using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Operations;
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
public sealed class LaunchInputCheckService(IProcedureRegistryService procedures, IOperationRegistryService operations) : ILaunchInputCheckService
{
    public async ValueTask<InputCheckResult> CheckWorkflowAsync(
        string workflowDefinitionId,
        string? procedureId,
        IReadOnlyDictionary<string, object?>? values,
        InputCheckOptions options,
        CancellationToken cancellationToken = default) =>
        Check(await LaunchInputs.ForWorkflowAsync(procedures, workflowDefinitionId, procedureId, cancellationToken).ConfigureAwait(false), values, options);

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
        return Check(inputs, values, options);
    }

    private static InputCheckResult Check(InputSpecification? inputs, IReadOnlyDictionary<string, object?>? values, InputCheckOptions options) =>
        inputs?.Check(values, options) ?? new InputCheckResult(values ?? new Dictionary<string, object?>(), []);
}
