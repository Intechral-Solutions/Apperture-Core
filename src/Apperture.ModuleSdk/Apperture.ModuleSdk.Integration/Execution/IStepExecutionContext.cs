using Apperture.ModuleSdk.Abstractions.Signals;
using Apperture.ModuleSdk.Integration.Configuration;

namespace Apperture.Core.Application.Execution;

/// <summary>
/// Execution context for a workflow step. Supplies the module id and slot-bound dependency resolution.
/// Step code receives this from the executor; it does not receive connection ids or the resolver directly.
/// </summary>
public interface IStepExecutionContext : IModulePlatformEmitContext
{
    /// <summary>
    /// Preferred module signal surface (events, logs, telemetry, correlation). ADR-0038.
    /// </summary>
    IStepExecutionSignals Signals { get; }

    /// <summary>
    /// Compatibility alias for <see cref="IStepExecutionSignals.Events"/> when the runtime registers an emitter; otherwise no-op.
    /// Prefer <see cref="Signals"/>.<see cref="IStepExecutionSignals.Events"/>.
    /// Retained for existing module/test call sites; new SDK authoring should not use this alias.
    /// </summary>
    [Obsolete("Use Signals.Events (ADR-0038). PlatformEvents remains a compatibility alias only.")]
    IModulePlatformEventEmitter PlatformEvents { get; }

    /// <summary>
    /// Resolves the slot to a live client of type T. Returns null if no active connection binding exists for the slot.
    /// Caller must dispose the result when T is IDisposable or IAsyncDisposable.
    /// </summary>
    /// <typeparam name="T">Expected client type (e.g. IDbConnection).</typeparam>
    /// <param name="slotName">Slot name declared by the module.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The resolved client, or null if the slot has no active connection binding.</returns>
    ValueTask<T?> ResolveSlotAsync<T>(string slotName, CancellationToken cancellationToken = default) where T : class;

    /// <summary>
    /// The settings of the integration this step runs for, as the class that describes them or as another class that names only
    /// some of them. A setting that was never saved has the default its module declares. Values are read when this is called, so
    /// a change made during a run is seen by the steps that follow.
    /// </summary>
    /// <exception cref="IntegrationConfigurationException">A saved value breaks its rules, or a required setting is missing. The message names every such setting.</exception>
    ValueTask<T> ReadSettingsAsync<T>(CancellationToken cancellationToken = default) where T : class;

    /// <summary>
    /// Which attempt at this step this is. 1 for the first. It is higher when an earlier attempt was interrupted, and then some or all of the
    /// step's work may already have been done.
    /// </summary>
    int Attempt => 1;

    /// <summary>
    /// Saves data for the steps after this one, as JSON of at most <see cref="StepData.MaxBytes"/> bytes. It is saved together with the
    /// outcome of this step, so nothing is saved when the step fails or is interrupted. Calling it again replaces the data. Operators do not
    /// see it, but it is stored as plain text, so it must not contain secrets.
    /// </summary>
    /// <exception cref="InvalidOperationException">The data is too large.</exception>
    void SaveStepData<T>(T data) where T : class =>
        throw new NotSupportedException("This host does not keep step data.");

    /// <summary>
    /// What an earlier step of the same run saved with <see cref="SaveStepData{T}"/>. It is there also when another worker, or the same one
    /// after a restart, continues the run. Memory of the worker is not.
    /// </summary>
    /// <exception cref="StepDataMissingException">
    /// The step saved nothing. This also happens when it was interrupted and an operator confirmed that its work was done.
    /// </exception>
    ValueTask<T> ReadStepDataAsync<T>(string stepName, CancellationToken cancellationToken = default) where T : class =>
        throw new NotSupportedException("This host does not keep step data.");
}
