using System.Text.Json;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Procedures;
using Apperture.Core.Domain.Scheduling;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Core.Application.Scheduling;

/// <summary>The procedure a schedule starts. A problem says why it cannot be told; neither means that no procedure starts its target.</summary>
public sealed record ScheduleProcedureChoice(ProcedureDefinition? Procedure, string? Problem);

/// <summary>
/// Finds the procedure of a schedule. The page that saves a schedule and the worker that starts it both ask here, so what was
/// checked is what runs.
/// </summary>
public static class ScheduleProcedures
{
    /// <summary>
    /// The named procedure, or else the only one of the module that starts the target. Several candidates are a problem: they may
    /// need different connections and inputs, so taking the first would be a guess.
    /// </summary>
    public static async ValueTask<ScheduleProcedureChoice> FindAsync(
        IProcedureRegistryService procedures,
        string moduleId,
        ScheduleDefinition schedule,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(procedures);
        ArgumentNullException.ThrowIfNull(schedule);
        var candidates = (await procedures.GetByModuleAsync(moduleId, cancellationToken).ConfigureAwait(false))
            .Where(p => JobTypeOf(p) == schedule.Target.JobType
                && string.Equals(p.TargetDefinitionId, schedule.Target.DefinitionId, StringComparison.Ordinal))
            .ToList();

        if (!string.IsNullOrWhiteSpace(schedule.ProcedureId))
        {
            return candidates.FirstOrDefault(p => string.Equals(p.Id, schedule.ProcedureId, StringComparison.Ordinal)) is { } named
                ? new(named, null)
                : new(null, $"Procedure '{schedule.ProcedureId}' is not available, or no longer starts what this schedule was made for.");
        }

        return candidates.Count > 1
            ? new(null, $"Choose the procedure to run. Several start the same work: {string.Join(", ", candidates.Select(p => p.DisplayName))}.")
            : new(candidates.SingleOrDefault(), null);
    }

    /// <summary>The kind of schedule target that a procedure is started through.</summary>
    public static ScheduledJobType JobTypeOf(ProcedureDefinition procedure)
    {
        ArgumentNullException.ThrowIfNull(procedure);
        return procedure.LaunchKind == ProcedureLaunchKind.Operation ? ScheduledJobType.ModuleOperationExecution : ScheduledJobType.WorkflowExecution;
    }

    /// <summary>Entered values as they are saved with a schedule. Null when there are none.</summary>
    public static string? ToInputsJson(IReadOnlyDictionary<string, object?>? inputs) =>
        inputs is { Count: > 0 } ? JsonSerializer.Serialize(inputs) : null;

    /// <summary>
    /// The saved inputs with only the named ones changed, and removed where the new value is null. Two people who change different
    /// inputs at the same time therefore keep each other's work.
    /// </summary>
    public static string? Change(string? inputsJson, IReadOnlyDictionary<string, object?> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        // Values that cannot be read are lost already. Starting again from none lets the operator correct the schedule.
        _ = InputReading.TryReadSaved(inputsJson, out var saved);
        var inputs = (saved ?? new Dictionary<string, object?>()).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
        foreach (var (name, value) in changes)
        {
            if (value is null or JsonElement { ValueKind: JsonValueKind.Null })
                inputs.Remove(name);
            else
                inputs[name] = value;
        }

        return ToInputsJson(inputs);
    }
}
