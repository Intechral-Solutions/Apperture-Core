using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Procedures;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Core.Application.Services;

/// <summary>What a run is started for. Without a procedure, only what the operation itself declares can be checked.</summary>
public sealed record LaunchTarget(ProcedureLaunchKind Kind, string DefinitionId, string? ProcedureId)
{
    public static LaunchTarget Of(ProcedureDefinition procedure)
    {
        ArgumentNullException.ThrowIfNull(procedure);
        return new(procedure.LaunchKind, procedure.TargetDefinitionId, procedure.Id);
    }
}

/// <summary>
/// Works out the values of a run before it exists, and where each came from. Every way to start a run asks here: a person, an
/// API caller, a schedule and a retry.
/// </summary>
public interface ILaunchInputService
{
    /// <summary>
    /// The values of a new run: what was given, else the integration's saved setting, else the default. Settings apply only to a
    /// named procedure. Without a description that applies, the given values are returned as they are.
    /// </summary>
    /// <param name="target">What is started.</param>
    /// <param name="integrationId">The integration whose settings apply.</param>
    /// <param name="values">What was given.</param>
    /// <param name="givenSource"><see cref="InputSources.Entered"/> or <see cref="InputSources.Schedule"/>.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    ValueTask<InputCheckResult> ResolveAsync(
        LaunchTarget target,
        string integrationId,
        IReadOnlyDictionary<string, object?>? values,
        string givenSource,
        CancellationToken cancellationToken = default);

    /// <summary>What a run would use if nothing were given, for a form to open with. A missing required value is not a problem here.</summary>
    ValueTask<InputCheckResult> GetStartingValuesAsync(LaunchTarget target, string integrationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The values of a run that repeats an earlier one. Settings are not looked at, so a setting that changed since does not
    /// change the repeated run, and each value keeps the source it had.
    /// </summary>
    ValueTask<InputCheckResult> RepeatAsync(
        LaunchTarget target,
        IReadOnlyDictionary<string, object?>? savedValues,
        IReadOnlyDictionary<string, string> savedSources,
        CancellationToken cancellationToken = default);

    /// <summary>The values of a run for which Apperture chose the values, such as the retry of one item. Settings are not looked at.</summary>
    ValueTask<InputCheckResult> ResolvePlatformStartAsync(
        LaunchTarget target,
        IReadOnlyDictionary<string, object?>? values,
        CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <remarks>
/// A launch that names a procedure must name one that starts the target. A launch without a description that applies still may
/// not give values that Apperture sets, such as the link from a retry to its original item.
/// </remarks>
public sealed class LaunchInputService(
    IProcedureRegistryService procedures,
    IOperationRegistryService operations,
    IIntegrationSettingsResolver settings) : ILaunchInputService
{
    private static readonly InputCheckOptions StartingValues = InputCheckOptions.Launch with { RequireValues = false };

    public ValueTask<InputCheckResult> ResolveAsync(
        LaunchTarget target,
        string integrationId,
        IReadOnlyDictionary<string, object?>? values,
        string givenSource,
        CancellationToken cancellationToken = default) =>
        LaunchAsync(target, integrationId, values, givenSource, InputCheckOptions.Launch, cancellationToken);

    public ValueTask<InputCheckResult> GetStartingValuesAsync(LaunchTarget target, string integrationId, CancellationToken cancellationToken = default) =>
        LaunchAsync(target, integrationId, null, InputSources.Entered, StartingValues, cancellationToken);

    public async ValueTask<InputCheckResult> RepeatAsync(
        LaunchTarget target,
        IReadOnlyDictionary<string, object?>? savedValues,
        IReadOnlyDictionary<string, string> savedSources,
        CancellationToken cancellationToken = default)
    {
        // The name of a procedure that has since gone is not held against a saved run: it could always be repeated.
        var (inputs, _) = await DescribeAsync(target, cancellationToken).ConfigureAwait(false);
        var result = inputs?.Check(savedValues, InputCheckOptions.Retry) ?? AsGiven(savedValues, InputSources.Entered);
        return result with { Sources = InputSources.Repeat(result, savedSources) };
    }

    public async ValueTask<InputCheckResult> ResolvePlatformStartAsync(
        LaunchTarget target,
        IReadOnlyDictionary<string, object?>? values,
        CancellationToken cancellationToken = default)
    {
        var (inputs, _) = await DescribeAsync(target, cancellationToken).ConfigureAwait(false);
        return inputs?.Resolve(values, InputCheckOptions.PlatformStart, InputSources.Apperture, null) ?? AsGiven(values, InputSources.Apperture);
    }

    private async ValueTask<InputCheckResult> LaunchAsync(
        LaunchTarget target,
        string integrationId,
        IReadOnlyDictionary<string, object?>? values,
        string givenSource,
        InputCheckOptions options,
        CancellationToken cancellationToken)
    {
        var (inputs, procedure) = await DescribeAsync(target, cancellationToken).ConfigureAwait(false);
        if (procedure is null && !string.IsNullOrWhiteSpace(target.ProcedureId))
        {
            return new InputCheckResult(
                new Dictionary<string, object?>(),
                [new InputProblem("", $"Procedure '{target.ProcedureId}' does not start '{target.DefinitionId}'.")]);
        }

        if (inputs is not null)
        {
            var saved = procedure is not null && inputs.Fields.Any(f => f.FromSetting is not null)
                ? await ReadSavedSettingsAsync(integrationId, procedure.ModuleId, cancellationToken).ConfigureAwait(false)
                : null;
            return inputs.Resolve(values, options, givenSource, saved is null ? null : name => saved.GetValueOrDefault(name));
        }

        var given = AsGiven(values, givenSource);
        if (given.Values.Count == 0)
            return given;

        var setByApperture = (await procedures.ListAsync(cancellationToken).ConfigureAwait(false))
            .Where(p => p.LaunchKind == target.Kind && string.Equals(p.TargetDefinitionId, target.DefinitionId, StringComparison.Ordinal))
            .SelectMany(p => p.Inputs?.Fields ?? [])
            .Where(f => f.PlatformSupplied)
            .Select(f => f.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return given with { Problems = given.Values.Keys.Where(setByApperture.Contains).Select(InputProblem.SetByApperture).ToList() };
    }

    private async ValueTask<(InputSpecification? Inputs, ProcedureDefinition? Procedure)> DescribeAsync(LaunchTarget target, CancellationToken cancellationToken)
    {
        var procedure = await LaunchInputs.FindAsync(procedures, target.Kind, target.DefinitionId, target.ProcedureId, cancellationToken).ConfigureAwait(false);
        if (procedure?.Inputs is not null || target.Kind != ProcedureLaunchKind.Operation)
            return (procedure?.Inputs, procedure);

        var operation = await operations.GetOperationAsync(new OperationId(target.DefinitionId), cancellationToken).ConfigureAwait(false);
        return (operation?.Inputs, procedure);
    }

    /// <summary>Only what someone saved. A default is not a saved value: the input's own default says the same and is named as such.</summary>
    private async ValueTask<Dictionary<string, SavedSetting>> ReadSavedSettingsAsync(string integrationId, string moduleId, CancellationToken cancellationToken) =>
        (await settings.ListResolvedAsync(integrationId, moduleId, cancellationToken).ConfigureAwait(false))
            .Where(s => s.Source == PlatformSettingValueSource.Database && !s.IsSensitive)
            .ToDictionary(s => s.Key, s => new SavedSetting(s.CurrentValue, s.Problem), StringComparer.Ordinal);

    private static InputCheckResult AsGiven(IReadOnlyDictionary<string, object?>? values, string source)
    {
        values ??= new Dictionary<string, object?>();
        return new InputCheckResult(values, []) { Sources = values.ToDictionary(v => v.Key, _ => source, StringComparer.Ordinal) };
    }
}
