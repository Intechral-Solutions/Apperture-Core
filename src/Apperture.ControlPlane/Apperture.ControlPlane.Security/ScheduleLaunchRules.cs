using Apperture.Core.Application;
using Apperture.Core.Application.Scheduling;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Procedures;
using Apperture.Core.Domain.Scheduling;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ControlPlane.Security;

/// <summary>A schedule cannot be saved or turned on, because its procedure or its inputs do not fit. The message can be shown.</summary>
public sealed class ScheduleInputException(string message) : InvalidOperationException(message);

/// <summary>A person may manage schedules, but may not start what this one starts. The message can be shown.</summary>
public sealed class ScheduleStartForbiddenException(Exception cause)
    : UnauthorizedAccessException("You need permission to start this procedure before you can schedule it. " + cause.Message, cause);

/// <summary>
/// What must hold before a schedule may start a procedure later. Asked when a schedule is created, when its procedure or inputs
/// change and when it is turned on. Turning one off, renaming it, changing its times and deleting it do not ask.
/// </summary>
public interface IScheduleLaunchRules
{
    /// <summary>
    /// The schedule with its procedure filled in and its inputs as they are saved: only what was entered, each as its declared type.
    /// </summary>
    /// <param name="proposed">The schedule as it would be saved.</param>
    /// <param name="isNew">A new schedule must have a procedure. An older one may start work that no procedure describes.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <exception cref="ScheduleStartForbiddenException">The person may not start the procedure.</exception>
    /// <exception cref="ScheduleInputException">There is no such procedure, or a run could not start with these inputs.</exception>
    ValueTask<ScheduleDefinition> AcceptAsync(ScheduleDefinition proposed, bool isNew, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed class ScheduleLaunchRules(
    IIntegrationRepository integrations,
    IProcedureRegistryService procedures,
    IProcedureStartAuthorizationService startAuth,
    ILaunchInputService inputs) : IScheduleLaunchRules
{
    public async ValueTask<ScheduleDefinition> AcceptAsync(ScheduleDefinition proposed, bool isNew, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        if (proposed.IntegrationId is not { } integrationId)
        {
            if (proposed.ProcedureId is not null || proposed.InputsJson is not null)
                throw new ScheduleInputException("This schedule belongs to no integration, so it cannot have a procedure or inputs.");
            await EnsureCanStartAsync(null, proposed.Target, cancellationToken).ConfigureAwait(false);
            return proposed;
        }

        var integration = await integrations.GetByIdAsync(integrationId, cancellationToken).ConfigureAwait(false)
            ?? throw new ScheduleInputException($"Integration {integrationId.Value} not found.");

        if (proposed.ProcedureId is { } procedureId && string.IsNullOrWhiteSpace(proposed.Target.JobConfiguration))
        {
            var named = await procedures.GetProcedureAsync(procedureId, cancellationToken).ConfigureAwait(false);
            if (named is null || !string.Equals(named.ModuleId, integration.ModuleId, StringComparison.Ordinal))
                throw new ScheduleInputException($"This integration has no procedure '{procedureId}'.");
            proposed = proposed with { Target = ScheduledTarget.For(ScheduleProcedures.JobTypeOf(named), named.TargetDefinitionId) };
        }

        var choice = await ScheduleProcedures.FindAsync(procedures, integration.ModuleId, proposed, cancellationToken).ConfigureAwait(false);
        if (choice.Problem is not null)
            throw new ScheduleInputException(choice.Problem);
        if (choice.Procedure is null && (isNew || proposed.InputsJson is not null))
            throw new ScheduleInputException($"No procedure of this integration starts '{proposed.Target.DefinitionId}', so it cannot be scheduled.");

        await EnsureCanStartAsync(choice.Procedure, proposed.Target, cancellationToken).ConfigureAwait(false);
        if (choice.Procedure is not { } procedure)
            return proposed;

        if (!InputReading.TryReadSaved(proposed.InputsJson, out var saved))
            throw new ScheduleInputException("The inputs saved with this schedule cannot be read. Enter them again.");

        var check = await inputs
            .ResolveAsync(LaunchTarget.Of(procedure), integrationId.Value, saved, InputSources.Schedule, cancellationToken)
            .ConfigureAwait(false);
        if (!check.IsValid)
            throw new ScheduleInputException(check.Message);

        return proposed with
        {
            ProcedureId = procedure.Id,
            InputsJson = ScheduleProcedures.ToInputsJson(
                check.Values.Where(v => check.Sources.GetValueOrDefault(v.Key) == InputSources.Schedule).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal)),
        };
    }

    private async ValueTask EnsureCanStartAsync(ProcedureDefinition? procedure, ScheduledTarget target, CancellationToken cancellationToken)
    {
        try
        {
            if (procedure is not null)
                await startAuth.EnsureProcedurePermissionsAsync(procedure, cancellationToken).ConfigureAwait(false);
            await startAuth.EnsureCanStartTargetAsync(
                target.JobType == ScheduledJobType.ModuleOperationExecution ? ProcedureLaunchKind.Operation : ProcedureLaunchKind.Workflow,
                target.DefinitionId ?? throw new ScheduleInputException("This schedule does not say what to start."),
                cancellationToken).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new ScheduleStartForbiddenException(ex);
        }
    }
}
