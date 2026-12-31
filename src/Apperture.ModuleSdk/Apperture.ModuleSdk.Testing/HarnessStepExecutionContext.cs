using Apperture.Core.Application.Execution;
using Apperture.Core.Application.OperationItems;
using Apperture.ModuleSdk.Abstractions.Signals;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ModuleSdk.Testing;

/// <summary>Test <see cref="IStepExecutionContext"/> for module harness (Epic 103C / SDK-3A).</summary>
public sealed class HarnessStepExecutionContext : IStepExecutionContext
{
    private readonly Func<string, object?>? _slotResolver;
    private readonly InputSpecification _declaredSettings;
    private readonly IReadOnlyDictionary<string, object?> _settings;
    private readonly Dictionary<string, string> _earlierData = new(StringComparer.Ordinal);
    private string? _savedData;

    public HarnessStepExecutionContext(
        string moduleId,
        IModulePlatformEventEmitter events,
        IModuleOperationalLogger logs,
        IModuleTelemetry telemetry,
        string? integrationId = null,
        string? runId = null,
        string? procedureId = null,
        string? scheduleId = null,
        string? correlationId = null,
        string? causationId = null,
        Func<string, object?>? slotResolver = null,
        IOperationItemStore? operationItemStore = null,
        InputSpecification? declaredSettings = null,
        IReadOnlyDictionary<string, object?>? settings = null)
    {
        ModuleId = moduleId ?? throw new ArgumentNullException(nameof(moduleId));
        IntegrationId = integrationId;
        RunId = runId;
        ProcedureId = procedureId;
        ScheduleId = scheduleId;
        CorrelationId = correlationId;
        CausationId = causationId;
        _slotResolver = slotResolver;
        _declaredSettings = declaredSettings ?? IntegrationConfiguration.Empty.Settings;
        _settings = settings ?? new Dictionary<string, object?>();

        IOperationItemWriter writer = operationItemStore is null
            ? NullOperationItemWriter.Instance
            : new ContextBoundOperationItemWriter(operationItemStore, this);

        Signals = new HarnessStepExecutionSignals(this, events, logs, telemetry, writer);
        PlatformEvents = Signals.Events;
    }

    public string ModuleId { get; }

    public string? IntegrationId { get; }

    public string? RunId { get; }

    public string? ProcedureId { get; }

    public string? ScheduleId { get; }

    public string? CorrelationId { get; }

    public string? CausationId { get; }

    public string? ResourceContextId { get; }

    public IStepExecutionSignals Signals { get; }

    [Obsolete("Use Signals.Events (ADR-0038). PlatformEvents remains a compatibility alias only.")]
    public IModulePlatformEventEmitter PlatformEvents { get; }

    public ValueTask<T?> ResolveSlotAsync<T>(string slotName, CancellationToken cancellationToken = default)
        where T : class
    {
        _ = cancellationToken;
        if (_slotResolver is null)
            return ValueTask.FromResult<T?>(null);

        var value = _slotResolver(slotName);
        return ValueTask.FromResult(value as T);
    }

    public ValueTask<T> ReadSettingsAsync<T>(CancellationToken cancellationToken = default)
        where T : class =>
        ValueTask.FromResult(IntegrationSettingsReader.Read<T>(_declaredSettings, _settings));

    /// <summary>Set this to test a step that runs again after an interruption.</summary>
    public int Attempt { get; set; } = 1;

    /// <summary>Makes <paramref name="data"/> what the earlier step <paramref name="stepName"/> saved.</summary>
    public HarnessStepExecutionContext WithStepData<T>(string stepName, T data)
        where T : class
    {
        _earlierData[stepName] = StepData.ToJson(data);
        return this;
    }

    public void SaveStepData<T>(T data)
        where T : class =>
        _savedData = StepData.ToJson(data);

    /// <summary>What the step under test saved for later steps, or null.</summary>
    public T? GetSavedStepData<T>()
        where T : class =>
        _savedData is null ? null : StepData.FromJson<T>("this step", _savedData);

    public ValueTask<T> ReadStepDataAsync<T>(string stepName, CancellationToken cancellationToken = default)
        where T : class =>
        ValueTask.FromResult(StepData.FromJson<T>(stepName, _earlierData.GetValueOrDefault(stepName)));
}
