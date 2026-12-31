using Apperture.Core.Application;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Procedures;
using Apperture.RuntimePlane.Abstractions;

namespace Apperture.ControlPlane.Security;

/// <summary>
/// Decides whether the current person may start a procedure. A launch and a schedule ask the same question, because whoever
/// schedules a procedure starts it later.
/// </summary>
public interface IProcedureStartAuthorizationService
{
    /// <exception cref="UnauthorizedAccessException">The procedure asks for permissions the person does not have.</exception>
    ValueTask EnsureProcedurePermissionsAsync(ProcedureDefinition procedure, CancellationToken cancellationToken = default);

    /// <exception cref="UnauthorizedAccessException">The person may not start this workflow or operation.</exception>
    ValueTask EnsureCanStartTargetAsync(ProcedureLaunchKind kind, string targetDefinitionId, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed class ProcedureStartAuthorizationService(
    IPrincipalContext principalContext,
    IExecutablePermissionEvaluator permissionEvaluator,
    IWorkflowStartAuthorizationService workflowStartAuth,
    IOperationStartAuthorizationService operationStartAuth) : IProcedureStartAuthorizationService
{
    public async ValueTask EnsureProcedurePermissionsAsync(ProcedureDefinition procedure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(procedure);
        if (procedure.RequiredPermissions is not { Count: > 0 } required)
            return;

        var actor = await principalContext.GetCurrentActorAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new UnauthorizedAccessException("No authenticated actor.");
        if (!await permissionEvaluator.EvaluateAllAsync(actor, required, cancellationToken).ConfigureAwait(false))
            throw new UnauthorizedAccessException("Not authorized for this procedure.");
    }

    public ValueTask EnsureCanStartTargetAsync(ProcedureLaunchKind kind, string targetDefinitionId, CancellationToken cancellationToken = default) =>
        kind switch
        {
            ProcedureLaunchKind.Workflow => workflowStartAuth.EnsureCanStartWorkflowAsync(new WorkflowDefinitionId(targetDefinitionId), cancellationToken),
            ProcedureLaunchKind.Operation => operationStartAuth.EnsureCanStartOperationAsync(new OperationId(targetDefinitionId), cancellationToken),
            _ => throw new UnauthorizedAccessException($"Unsupported launch kind '{kind}'."),
        };
}
