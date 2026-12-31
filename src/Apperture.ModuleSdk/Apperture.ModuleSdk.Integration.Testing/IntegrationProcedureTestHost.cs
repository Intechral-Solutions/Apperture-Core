using System.Collections.Concurrent;
using System.Data;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.OperationItems;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Procedures;
using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Abstractions.Signals;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ModuleSdk.Integration.Testing;

public enum IntegrationExecutionOrigin
{
    Manual = 0,
    Scheduled = 1,
}

public sealed record IntegrationExecutionIdentity(
    string RunId,
    string IntegrationId,
    string ModuleId,
    string? ProcedureId,
    IntegrationExecutionOrigin Origin,
    string? CorrelationId,
    string? ScheduleId)
{
    public static IntegrationExecutionIdentity Create(
        string moduleId,
        string? procedureId,
        IntegrationExecutionOrigin origin = IntegrationExecutionOrigin.Manual,
        string? integrationId = null,
        string? runId = null,
        string? correlationId = null,
        string? scheduleId = null) =>
        new(
            runId ?? Guid.NewGuid().ToString("N")[..24],
            integrationId ?? $"{moduleId}.test",
            moduleId,
            procedureId,
            origin,
            correlationId ?? Guid.NewGuid().ToString("N"),
            origin == IntegrationExecutionOrigin.Scheduled ? scheduleId ?? Guid.NewGuid().ToString("N")[..24] : scheduleId);
}

public sealed class TestTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    public TestTimeProvider(DateTimeOffset? utcNow = null) =>
        _utcNow = utcNow ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan by) => _utcNow = _utcNow.Add(by);
}

public sealed record CapturedPlatformEvent(
    string Type,
    string SignalName,
    object? Payload,
    DateTimeOffset OccurredAtUtc,
    string ModuleId,
    string? IntegrationId,
    string? RunId,
    string? ProcedureId,
    string? ScheduleId,
    string? CorrelationId);

public sealed record CapturedOperationalLog(
    OperationalLogLevel Level,
    string Code,
    string Message,
    IReadOnlyDictionary<string, object?>? Data);

public sealed record IntegrationProcedureExecution(
    IntegrationExecutionIdentity Identity,
    ProcedureExecutionOutcome Outcome,
    object? Result,
    IReadOnlyList<CapturedPlatformEvent> PublishedEvents,
    IReadOnlyList<CapturedOperationalLog> Logs,
    IReadOnlyList<OperationGroup> OperationGroups,
    IReadOnlyList<OperationItem> OperationItems);

/// <summary>
/// Runs a module's procedures without a worker, a database or a management host.
/// </summary>
/// <remarks>
/// Declared inputs behave as they do in production: values are checked and typed as at launch, an input that is linked to a setting
/// takes the value saved with <see cref="WithSetting"/> when none is given, and a launch that would be refused throws. A step that looks up a name its procedure or operation does not declare also throws
/// (<see cref="UndeclaredInputException"/>), because an operator could never supply that value.
/// </remarks>
public sealed class IntegrationProcedureTestHost
{
    private readonly IModule _module;
    private readonly IReadOnlyList<IOperationItemRetryHandler> _retryHandlers;
    private readonly Dictionary<string, object?> _slots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object?> _settings = new(StringComparer.Ordinal);

    public IntegrationProcedureTestHost(IModule module, IEnumerable<IOperationItemRetryHandler>? retryHandlers = null)
    {
        ModuleInputValidator.ThrowIfInvalid([module]);
        IntegrationConfigurationValidator.ThrowIfInvalid([module]);
        _module = module;
        _retryHandlers = retryHandlers?.ToList() ?? [];
    }

    public static IntegrationProcedureTestHost For(IModule module, IEnumerable<IOperationItemRetryHandler>? retryHandlers = null) =>
        new(module, retryHandlers);

    public IntegrationProcedureTestHost WithSlot(string slotName, object slotValue)
    {
        _slots[slotName] = slotValue;
        return this;
    }

    /// <summary>Saves a setting for the integration. A setting that is not saved has the default the module declares.</summary>
    public IntegrationProcedureTestHost WithSetting(string name, object? value)
    {
        _settings[name] = value;
        return this;
    }

    /// <summary>Saves a secret setting for the integration.</summary>
    public IntegrationProcedureTestHost WithSecret(string name, string plaintext) =>
        WithSetting(name, new SecretInput(_ => ValueTask.FromResult(plaintext)));

    public async Task<IntegrationProcedureExecution> ExecuteProcedureAsync(
        string procedureId,
        IReadOnlyDictionary<string, object?>? input = null,
        IntegrationExecutionIdentity? identity = null,
        TestTimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        var manifest = _module.GetManifest();
        var procedure = manifest.Procedures?.FirstOrDefault(x => string.Equals(x.Id, procedureId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Procedure '{procedureId}' was not found on module '{manifest.Id}'.");

        identity ??= IntegrationExecutionIdentity.Create(manifest.Id, procedureId);
        timeProvider ??= new TestTimeProvider();

        return procedure.LaunchKind switch
        {
            ProcedureLaunchKind.Workflow => await ExecuteWorkflowAsync(
                new WorkflowDefinitionId(procedure.TargetDefinitionId),
                Accept(procedure.Inputs, input, InputCheckOptions.Launch, identity),
                identity,
                timeProvider,
                cancellationToken).ConfigureAwait(false),
            ProcedureLaunchKind.Operation => await ExecuteOperationAsync(
                new OperationId(procedure.TargetDefinitionId),
                procedure.Inputs,
                input,
                identity,
                timeProvider,
                cancellationToken).ConfigureAwait(false),
            _ => throw new InvalidOperationException($"Unsupported procedure launch kind '{procedure.LaunchKind}'.")
        };
    }

    public Task<IntegrationProcedureExecution> ExecuteWorkflowDefinitionAsync(
        string workflowDefinitionId,
        IReadOnlyDictionary<string, object?>? input = null,
        IntegrationExecutionIdentity? identity = null,
        TestTimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        identity ??= IntegrationExecutionIdentity.Create(_module.GetManifest().Id, procedureId: null);
        return ExecuteWorkflowAsync(
            new WorkflowDefinitionId(workflowDefinitionId),
            // No procedure is named, so nothing says what the values should be. This is how the worker treats such a run too.
            Accept(null, input, InputCheckOptions.Launch, identity),
            identity,
            timeProvider ?? new TestTimeProvider(),
            cancellationToken);
    }

    public async Task<IntegrationProcedureExecution> ExecuteRetryAsync(
        OperationItem item,
        OperationGroup group,
        string clientIdempotencyKey,
        TestTimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        var handler = _retryHandlers.FirstOrDefault(x => x.Supports(item, group))
            ?? throw new InvalidOperationException($"No retry handler supports module '{group.ModuleId}' / operation '{group.OperationKind}'.");

        var eligibility = handler.Evaluate(item, group);
        if (!eligibility.CanRetry)
            throw new InvalidOperationException(eligibility.BlockReasonMessage ?? eligibility.BlockReasonCode ?? "Retry blocked.");

        var retryAttemptId = Guid.NewGuid().ToString("N")[..24];
        var startPlan = handler.BuildStartPlan(new OperationItemRetryBuildContext(
            item,
            group,
            retryAttemptId,
            clientIdempotencyKey,
            group.RunId));

        var identity = IntegrationExecutionIdentity.Create(
            group.ModuleId,
            startPlan.ProcedureId,
            IntegrationExecutionOrigin.Manual,
            startPlan.IntegrationId ?? group.IntegrationId,
            runId: Guid.NewGuid().ToString("N")[..24],
            correlationId: retryAttemptId);
        var procedure = _module.GetManifest().Procedures?.FirstOrDefault(p =>
            p.LaunchKind == ProcedureLaunchKind.Workflow
            && string.Equals(p.Id, startPlan.ProcedureId, StringComparison.Ordinal)
            && string.Equals(p.TargetDefinitionId, startPlan.WorkflowDefinitionId.Value, StringComparison.Ordinal));

        return await ExecuteWorkflowAsync(
            startPlan.WorkflowDefinitionId,
            Accept(procedure?.Inputs, startPlan.Parameters, InputCheckOptions.PlatformStart, identity),
            identity,
            timeProvider ?? new TestTimeProvider(),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<IntegrationProcedureExecution> ExecuteWorkflowAsync(
        WorkflowDefinitionId workflowDefinitionId,
        IReadOnlyDictionary<string, object?> parameters,
        IntegrationExecutionIdentity identity,
        TestTimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var definition = await _module.GetDefinitionsAsync(cancellationToken)
            .FirstOrDefaultAsync(x => x.Id == workflowDefinitionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Workflow definition '{workflowDefinitionId.Value}' was not found.");

        var registry = BuildRegistry();
        var recorder = new TestExecutionRecorder(_module.GetManifest(), identity, timeProvider, ResolveSlot, DeclaredSettings, _settings);

        object? lastResult = null;
        try
        {
            foreach (var stepName in definition.StepNames)
            {
                cancellationToken.ThrowIfCancellationRequested();
                lastResult = await registry.Resolve(_module.GetManifest().Id, stepName)
                    .ExecuteAsync(recorder.Context, parameters, cancellationToken)
                    .ConfigureAwait(false);
                recorder.Context.EndStep(stepName);
            }

            return recorder.BuildExecution(
                recorder.DeriveProcedureOutcome(),
                lastResult);
        }
        catch (OperationCanceledException)
        {
            return recorder.BuildExecution(
                ProcedureExecutionOutcome.Cancelled("Execution cancelled."),
                null);
        }
        catch (OperatorExecutionFailureException ex)
        {
            return recorder.BuildExecution(
                ProcedureExecutionOutcome.Failed("operator_execution_failed", ex.Summary),
                ex.Diagnostics);
        }
        catch (StepOutcomeUnknownException ex)
        {
            return recorder.BuildExecution(
                ProcedureExecutionOutcome.Failed("step_outcome_unknown", ex.Message),
                ex);
        }
        catch (Exception ex) when (ex is not UndeclaredInputException)
        {
            return recorder.BuildExecution(
                ProcedureExecutionOutcome.Failed("unexpected_exception", ex.Message),
                ex);
        }
    }

    private async Task<IntegrationProcedureExecution> ExecuteOperationAsync(
        OperationId operationId,
        InputSpecification? procedureInputs,
        IReadOnlyDictionary<string, object?>? input,
        IntegrationExecutionIdentity identity,
        TestTimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var definitionProvider = _module as IOperationDefinitionProvider
            ?? throw new InvalidOperationException($"Module '{identity.ModuleId}' does not provide operations.");
        var definition = await definitionProvider.GetOperationsAsync(cancellationToken)
            .FirstOrDefaultAsync(x => x.Id == operationId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Operation definition '{operationId.Value}' was not found.");

        var registry = BuildRegistry();
        var recorder = new TestExecutionRecorder(_module.GetManifest(), identity, timeProvider, ResolveSlot, DeclaredSettings, _settings);
        var parameters = Accept(procedureInputs ?? definition.Inputs, input, InputCheckOptions.Launch, identity);

        try
        {
            var result = await registry.Resolve(_module.GetManifest().Id, definition.Name)
                .ExecuteAsync(recorder.Context, parameters, cancellationToken)
                .ConfigureAwait(false);
            return recorder.BuildExecution(recorder.DeriveProcedureOutcome(), result);
        }
        catch (OperationCanceledException)
        {
            return recorder.BuildExecution(ProcedureExecutionOutcome.Cancelled("Execution cancelled."), null);
        }
        catch (OperatorExecutionFailureException ex)
        {
            return recorder.BuildExecution(
                ProcedureExecutionOutcome.Failed("operator_execution_failed", ex.Summary),
                ex.Diagnostics);
        }
        catch (StepOutcomeUnknownException ex)
        {
            return recorder.BuildExecution(
                ProcedureExecutionOutcome.Failed("step_outcome_unknown", ex.Message),
                ex);
        }
        catch (Exception ex) when (ex is not UndeclaredInputException)
        {
            return recorder.BuildExecution(
                ProcedureExecutionOutcome.Failed("unexpected_exception", ex.Message),
                ex);
        }
    }

    private InputSpecification DeclaredSettings =>
        (_module as IIntegrationConfigurationContributor)?.GetIntegrationConfiguration().Settings ?? IntegrationConfiguration.Empty.Settings;

    private StepRegistry BuildRegistry()
    {
        if (_module is not IModuleStepHandlerRegistrar registrar)
            throw new InvalidOperationException($"Module '{_module.GetManifest().Id}' does not register step handlers.");

        var registry = new StepRegistry();
        registrar.RegisterStepHandlers(registry);
        return registry;
    }

    private object? ResolveSlot(string slotName)
    {
        if (!_slots.TryGetValue(slotName, out var value))
            return null;

        if (value is Func<object?> factory)
            return factory();

        if (value is Func<IDbConnection> dbFactory)
            return dbFactory();

        return value;
    }

    /// <summary>The values as steps receive them, or an exception when production would refuse to start the run.</summary>
    private IReadOnlyDictionary<string, object?> Accept(
        InputSpecification? inputs,
        IReadOnlyDictionary<string, object?>? values,
        InputCheckOptions options,
        IntegrationExecutionIdentity identity)
    {
        var accepted = values;
        if (inputs is not null)
        {
            // As in production: a launch falls back on the saved settings, and a start by Apperture does not.
            var result = options == InputCheckOptions.PlatformStart
                ? inputs.Resolve(values, options, InputSources.Apperture, null)
                : inputs.Resolve(
                    values,
                    options,
                    identity.Origin == IntegrationExecutionOrigin.Scheduled ? InputSources.Schedule : InputSources.Entered,
                    name => _settings.TryGetValue(name, out var saved) ? new SavedSetting(saved) : null);
            if (!result.IsValid)
                throw new InvalidOperationException($"The launch of '{identity.ProcedureId}' would be refused. {result.Message}");
            accepted = result.Values;
        }

        var parameters = new Dictionary<string, object?>(accepted ?? new Dictionary<string, object?>(), StringComparer.Ordinal)
        {
            ["__appertureRunId"] = identity.RunId,
        };
        return inputs is null ? parameters : new DeclaredInputs(inputs, parameters);
    }

    private sealed class StepRegistry : IStepHandlerRegistry
    {
        private readonly ConcurrentDictionary<string, IStepHandler> _handlers = new(StringComparer.Ordinal);

        public void Register(string moduleId, string stepName, IStepHandler handler) =>
            _handlers[$"{moduleId}:{stepName}"] = handler;

        public IStepHandler? Get(string moduleId, string stepName) =>
            _handlers.TryGetValue($"{moduleId}:{stepName}", out var handler)
                ? handler
                : null;

        public IStepHandler Resolve(string moduleId, string stepName) =>
            Get(moduleId, stepName)
            ?? throw new InvalidOperationException($"No step handler is registered for '{moduleId}:{stepName}'.");
    }

    private sealed class TestExecutionRecorder
    {
        private readonly RecordingPlatformEvents _events;
        private readonly RecordingOperationalLogs _logs;
        private readonly RecordingTelemetry _telemetry;
        private readonly InMemoryOperationItems _operationItems;

        public TestExecutionRecorder(
            ModuleManifest manifest,
            IntegrationExecutionIdentity identity,
            TestTimeProvider timeProvider,
            Func<string, object?> slotResolver,
            InputSpecification declaredSettings,
            IReadOnlyDictionary<string, object?> settings)
        {
            _events = new RecordingPlatformEvents(manifest, timeProvider);
            _logs = new RecordingOperationalLogs();
            _telemetry = new RecordingTelemetry();
            _operationItems = new InMemoryOperationItems(identity, timeProvider);
            Context = new TestStepExecutionContext(identity, _events, _logs, _telemetry, _operationItems, slotResolver, declaredSettings, settings);
        }

        public TestStepExecutionContext Context { get; }

        public ProcedureExecutionOutcome DeriveProcedureOutcome()
        {
            var groups = _operationItems.Groups;
            if (groups.Count == 0)
                return ProcedureExecutionOutcome.Succeeded();

            var succeeded = groups.Sum(g => g.SucceededCount);
            var failed = groups.Sum(g => g.FailedCount);
            var skipped = groups.Sum(g => g.SkippedCount);
            var total = succeeded + failed + skipped;
            var totals = new OperationGroupTotals(total, succeeded, failed, skipped);
            totals.EnsureInvariant();

            if (groups.Any(g => string.Equals(g.Status, OperationGroupStatuses.Failed, StringComparison.Ordinal)))
            {
                return new ProcedureExecutionOutcome(
                    ProcedureOutcomeKind.Failed,
                    ErrorCode: "operation_group_failed",
                    ErrorMessage: "One or more operation groups failed.",
                    Totals: totals);
            }

            if (groups.Any(g => string.Equals(g.Status, OperationGroupStatuses.CompletedWithErrors, StringComparison.Ordinal)))
                return ProcedureExecutionOutcome.PartialSuccess(totals);

            return ProcedureExecutionOutcome.Succeeded();
        }

        public IntegrationProcedureExecution BuildExecution(ProcedureExecutionOutcome outcome, object? result) =>
            new(
                Context.Identity,
                outcome,
                result,
                _events.Items,
                _logs.Items,
                _operationItems.Groups,
                _operationItems.Items);
    }

    private sealed class TestStepExecutionContext : IStepExecutionContext
    {
        private readonly Func<string, object?> _slotResolver;
        private readonly InputSpecification _declaredSettings;
        private readonly IReadOnlyDictionary<string, object?> _settings;
        private readonly Dictionary<string, string> _saved = new(StringComparer.Ordinal);
        private string? _saving;

        public TestStepExecutionContext(
            IntegrationExecutionIdentity identity,
            IModulePlatformEventEmitter events,
            IModuleOperationalLogger logs,
            IModuleTelemetry telemetry,
            IOperationItemWriter operationItems,
            Func<string, object?> slotResolver,
            InputSpecification declaredSettings,
            IReadOnlyDictionary<string, object?> settings)
        {
            Identity = identity;
            _slotResolver = slotResolver;
            _declaredSettings = declaredSettings;
            _settings = settings;
            Signals = new TestSignals(this, events, logs, telemetry, operationItems);
            PlatformEvents = events;
        }

        public IntegrationExecutionIdentity Identity { get; }
        public string ModuleId => Identity.ModuleId;
        public string? IntegrationId => Identity.IntegrationId;
        public string? RunId => Identity.RunId;
        public string? ProcedureId => Identity.ProcedureId;
        public string? ScheduleId => Identity.ScheduleId;
        public string? CorrelationId => Identity.CorrelationId;
        public string? CausationId => Identity.RunId;

        public string? ResourceContextId => null;
        public IStepExecutionSignals Signals { get; }
        [Obsolete("Use Signals.Events (ADR-0038). PlatformEvents remains a compatibility alias only.")]
        public IModulePlatformEventEmitter PlatformEvents { get; }

        public ValueTask<T?> ResolveSlotAsync<T>(string slotName, CancellationToken cancellationToken = default)
            where T : class =>
            ValueTask.FromResult(_slotResolver(slotName) as T);

        public ValueTask<T> ReadSettingsAsync<T>(CancellationToken cancellationToken = default)
            where T : class =>
            ValueTask.FromResult(IntegrationSettingsReader.Read<T>(_declaredSettings, _settings));

        public void SaveStepData<T>(T data)
            where T : class =>
            _saving = StepData.ToJson(data);

        public ValueTask<T> ReadStepDataAsync<T>(string stepName, CancellationToken cancellationToken = default)
            where T : class =>
            ValueTask.FromResult(StepData.FromJson<T>(stepName, _saved.GetValueOrDefault(stepName)));

        /// <summary>As in production, what a step saved can be read once the step has completed.</summary>
        public void EndStep(string stepName)
        {
            if (_saving is not null)
                _saved[stepName] = _saving;
            _saving = null;
        }
    }

    private sealed class TestSignals : IStepExecutionSignals
    {
        public TestSignals(
            IModulePlatformEmitContext correlation,
            IModulePlatformEventEmitter events,
            IModuleOperationalLogger logs,
            IModuleTelemetry telemetry,
            IOperationItemWriter operationItems)
        {
            Correlation = correlation;
            Events = events;
            Logs = logs;
            Telemetry = telemetry;
            OperationItems = operationItems;
        }

        public IModulePlatformEventEmitter Events { get; }
        public IModuleOperationalLogger Logs { get; }
        public IModuleTelemetry Telemetry { get; }
        public IModulePlatformEmitContext Correlation { get; }
        public IOperationItemWriter OperationItems { get; }
    }

    private sealed class RecordingPlatformEvents : IModulePlatformEventEmitter
    {
        private readonly ModuleManifest _manifest;
        private readonly TestTimeProvider _timeProvider;
        private readonly List<CapturedPlatformEvent> _items = [];

        public RecordingPlatformEvents(ModuleManifest manifest, TestTimeProvider timeProvider)
        {
            _manifest = manifest;
            _timeProvider = timeProvider;
        }

        public IReadOnlyList<CapturedPlatformEvent> Items => _items;

        public ValueTask<ModulePlatformEventEmitResult> EmitAsync(
            IModulePlatformEmitContext context,
            string signalName,
            object? payload,
            string? severityOverride = null,
            CancellationToken cancellationToken = default)
        {
            var signal = _manifest.Signals?.FirstOrDefault(x => string.Equals(x.Name, signalName, StringComparison.Ordinal));
            var type = $"apperture.module.{context.ModuleId.ToLowerInvariant()}.{signalName.Replace('_', '.').ToLowerInvariant()}";
            _items.Add(new CapturedPlatformEvent(
                type,
                signalName,
                payload,
                _timeProvider.GetUtcNow(),
                context.ModuleId,
                context.IntegrationId,
                context.RunId,
                context.ProcedureId,
                context.ScheduleId,
                context.CorrelationId));

            return ValueTask.FromResult(new ModulePlatformEventEmitResult(
                Emitted: true,
                EventId: Guid.NewGuid().ToString("N"),
                SkipReason: null,
                SkippedBecauseDisabled: false));
        }
    }

    private sealed class RecordingOperationalLogs : IModuleOperationalLogger
    {
        private readonly List<CapturedOperationalLog> _items = [];

        public IReadOnlyList<CapturedOperationalLog> Items => _items;

        public void LogOperational(OperationalLogLevel level, string code, string message, IReadOnlyDictionary<string, object?>? data = null) =>
            _items.Add(new CapturedOperationalLog(level, code, message, data));
    }

    private sealed class RecordingTelemetry : IModuleTelemetry
    {
        public void RecordCounter(string name, double value = 1, IReadOnlyDictionary<string, string>? tags = null)
        {
        }

        public IDisposable MeasureDuration(string name, IReadOnlyDictionary<string, string>? tags = null) =>
            NullScope.Instance;

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose()
            {
            }
        }
    }

    private sealed class InMemoryOperationItems : IOperationItemWriter
    {
        private readonly IntegrationExecutionIdentity _identity;
        private readonly TestTimeProvider _timeProvider;
        private readonly List<OperationGroup> _groups = [];
        private readonly List<OperationItem> _items = [];

        public InMemoryOperationItems(IntegrationExecutionIdentity identity, TestTimeProvider timeProvider)
        {
            _identity = identity;
            _timeProvider = timeProvider;
        }

        public IReadOnlyList<OperationGroup> Groups => _groups;
        public IReadOnlyList<OperationItem> Items => _items;

        public ValueTask<OperationGroup> BeginGroupAsync(
            string operationKind,
            string? sourceLabel = null,
            string? summaryJson = null,
            string? metadataJson = null,
            CancellationToken cancellationToken = default)
        {
            var now = _timeProvider.GetUtcNow();
            var group = new OperationGroup(
                Guid.NewGuid().ToString("N"),
                _identity.RunId,
                _identity.IntegrationId,
                _identity.ModuleId,
                _identity.ProcedureId,
                operationKind,
                sourceLabel,
                OperationGroupStatuses.Running,
                0,
                0,
                0,
                0,
                now,
                null,
                summaryJson,
                metadataJson,
                now,
                now);
            _groups.Add(group);
            return ValueTask.FromResult(group);
        }

        public ValueTask<OperationItem> AppendItemAsync(AppendOperationItemRequest request, CancellationToken cancellationToken = default)
        {
            var now = _timeProvider.GetUtcNow();
            var item = new OperationItem(
                Guid.NewGuid().ToString("N"),
                request.OperationGroupId,
                request.RunId,
                request.Sequence,
                request.SubjectKey,
                request.DisplayLabel,
                request.Status,
                request.ErrorCode,
                request.ErrorMessage,
                request.IsRetryable,
                request.RetryCount,
                request.LastAttemptedAtUtc ?? now,
                request.CompletedAtUtc ?? now,
                request.ChangeSummaryJson,
                request.MetadataJson,
                now,
                now);
            _items.Add(item);
            return ValueTask.FromResult(item);
        }

        public ValueTask<OperationGroup> CompleteGroupAsync(CompleteOperationGroupRequest request, CancellationToken cancellationToken = default)
        {
            var existing = _groups.First(x => x.OperationGroupId == request.OperationGroupId);
            var updated = existing with
            {
                Status = request.Status,
                TotalCount = request.TotalCount,
                SucceededCount = request.SucceededCount,
                FailedCount = request.FailedCount,
                SkippedCount = request.SkippedCount,
                SummaryJson = request.SummaryJson ?? existing.SummaryJson,
                CompletedAtUtc = request.CompletedAtUtc ?? _timeProvider.GetUtcNow(),
                UpdatedAtUtc = _timeProvider.GetUtcNow(),
            };
            _groups[_groups.FindIndex(x => x.OperationGroupId == request.OperationGroupId)] = updated;
            return ValueTask.FromResult(updated);
        }
    }
}
