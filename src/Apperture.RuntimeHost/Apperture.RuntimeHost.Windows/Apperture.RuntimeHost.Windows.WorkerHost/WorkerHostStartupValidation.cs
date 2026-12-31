using Apperture.Core.Domain.Workflow;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Domain.Operations;
using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Abstractions.Signals;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Engine.PlatformEvents;
using Microsoft.Extensions.Logging;

namespace Apperture.RuntimeHost.Windows.WorkerHost;

internal static class WorkerHostStartupValidation
{
    public static void ValidatePlatformEventPipeline(
        IModulePlatformEventEmitter emitter,
        bool platformEventsEnabled,
        ILogger logger)
    {
        if (ReferenceEquals(emitter, NullModulePlatformEventEmitter.Instance)
            || emitter is NullModulePlatformEventEmitter)
        {
            throw new InvalidOperationException(
                "WorkerHost resolved NullModulePlatformEventEmitter. "
                + "Module signals (e.g. HelloWorld demo.completed) would be silently dropped. "
                + "Register AddRuntimePlatformEvents and wire DefaultWorkflowExecutor with IModulePlatformEventEmitter.");
        }

        logger.LogInformation(
            "Worker platform-event pipeline: Emitter={EmitterType}; PlatformEvents:Enabled={Enabled}",
            emitter.GetType().Name,
            platformEventsEnabled);

        if (!platformEventsEnabled)
        {
            logger.LogWarning(
                "PlatformEvents:Enabled=false — module signals including HelloWorld demo.completed will not be persisted.");
        }
    }

    public static void ValidateModules(IReadOnlyList<IModule> modules)
    {
        if (modules.Count == 0)
            throw new InvalidOperationException("WorkerHost has no modules registered. Configure an explicit known-module list.");

        var seenModuleIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in modules)
        {
            var id = m.GetManifest().Id;
            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException("A module manifest has an empty Id.");
            if (!seenModuleIds.Add(id))
                throw new InvalidOperationException($"Duplicate module id '{id}' in WorkerHost module list.");
        }

        ModuleSignalManifestValidator.ThrowIfInvalid(modules);
        ModuleInputValidator.ThrowIfInvalid(modules);
        IntegrationConfigurationValidator.ThrowIfInvalid(modules);

        ThrowIfTimeLimitsInvalid(modules);
        ThrowIfRepeatRulesInvalid(modules);

        // Definition ownership guardrail:
        // - WorkflowDefinition.Id must be globally unique across loaded modules.
        // - WorkflowDefinition.ModuleId must match the owning module's manifest id.
        var seenDefinitionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in modules)
        {
            var moduleId = m.GetManifest().Id;
            var definitions = DrainDefinitions(m).GetAwaiter().GetResult();
            foreach (var d in definitions)
            {
                if (!string.Equals(d.ModuleId, moduleId, StringComparison.Ordinal))
                    throw new InvalidOperationException($"WorkflowDefinition '{d.Id.Value}' declares ModuleId '{d.ModuleId}' but is owned by module '{moduleId}'.");

                if (!seenDefinitionIds.Add(d.Id.Value))
                    throw new InvalidOperationException($"Duplicate workflow definition id '{d.Id.Value}' across loaded modules.");
            }
        }

        // Last, because the checks above say more exactly what is wrong with two equal ids.
        _ = StepTimeLimitSettings.For(modules);
    }

    private static void ThrowIfTimeLimitsInvalid(IReadOnlyList<IModule> modules)
    {
        var problems = new List<string>();
        foreach (var m in modules)
        {
            foreach (var d in DrainDefinitions(m).GetAwaiter().GetResult())
            {
                foreach (var (stepName, limit) in d.StepTimeLimits)
                {
                    if (!d.StepNames.Contains(stepName, StringComparer.Ordinal))
                        problems.Add($"workflow '{d.Id.Value}' sets a time limit for '{stepName}', which is not one of its steps");
                    else if (limit <= TimeSpan.Zero)
                        problems.Add($"workflow '{d.Id.Value}', step '{stepName}' has a time limit of {limit}, which must be longer than zero");
                }
            }

            foreach (var o in DrainOperations(m).GetAwaiter().GetResult())
            {
                if (o.TimeLimit <= TimeSpan.Zero)
                    problems.Add($"operation '{o.Id.Value}' has a time limit of {o.TimeLimit}, which must be longer than zero");
            }
        }

        if (problems.Count > 0)
            throw new InvalidOperationException("The worker cannot start because of these time limits: " + string.Join("; ", problems) + ".");
    }

    private static void ThrowIfRepeatRulesInvalid(IReadOnlyList<IModule> modules)
    {
        var problems = new List<string>();
        foreach (var m in modules)
        {
            foreach (var d in DrainDefinitions(m).GetAwaiter().GetResult())
            {
                foreach (var stepName in d.StepsSafeToRepeat.Where(x => !d.StepNames.Contains(x, StringComparer.Ordinal)))
                    problems.Add($"workflow '{d.Id.Value}' says that '{stepName}' is safe to repeat, which is not one of its steps");
                foreach (var (stepName, limit) in d.StepRepeatLimits)
                    Check($"workflow '{d.Id.Value}', step '{stepName}'", limit, d.StepsSafeToRepeat.Contains(stepName, StringComparer.Ordinal));
            }

            foreach (var o in DrainOperations(m).GetAwaiter().GetResult())
            {
                if (o.RepeatLimit is { } limit)
                    Check($"operation '{o.Id.Value}'", limit, o.SafeToRepeat);
            }
        }

        if (problems.Count > 0)
            throw new InvalidOperationException("The worker cannot start because of these repeat rules: " + string.Join("; ", problems) + ".");

        void Check(string what, int limit, bool safeToRepeat)
        {
            if (!safeToRepeat)
                problems.Add($"{what} has a number of repeats but is not marked as safe to repeat");
            else if (limit is < 1 or > StepRepeats.Max)
                problems.Add($"{what} repeats {limit} times, which must be from 1 to {StepRepeats.Max}");
        }
    }

    public static void ValidateHandlerOwnership(IStepHandlerRegistry registry, IReadOnlyList<IModule> modules)
    {
        // Collisions and cross-module registrations are refused at registration time by ModuleScopedStepHandlerRegistry.
        // Here: every step a module declares must have a handler, looked up exactly as the executor looks it up.
        var missing = new List<string>();
        foreach (var m in modules)
        {
            var moduleId = m.GetManifest().Id;
            foreach (var d in DrainDefinitions(m).GetAwaiter().GetResult())
            {
                foreach (var stepName in d.StepNames)
                {
                    if (registry.Get(d.ModuleId, stepName) is null)
                        missing.Add($"module '{moduleId}', workflow '{d.Id.Value}', step '{stepName}'");
                }
            }

            foreach (var o in DrainOperations(m).GetAwaiter().GetResult())
            {
                // An operation runs one step, named after the operation.
                if (registry.Get(o.ModuleId ?? "", o.Name) is null)
                    missing.Add($"module '{moduleId}', operation '{o.Id.Value}', step '{o.Name}'");
            }
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                "The worker cannot start because these declared steps have no registered handler: "
                + string.Join("; ", missing)
                + ". Register each handler in the module's RegisterStepHandlers.");
        }
    }

    private static async Task<IReadOnlyList<WorkflowDefinition>> DrainDefinitions(IModule module)
    {
        var list = new List<WorkflowDefinition>();
        await foreach (var d in module.GetDefinitionsAsync(CancellationToken.None).ConfigureAwait(false))
            list.Add(d);
        return list;
    }

    private static async Task<IReadOnlyList<OperationDefinition>> DrainOperations(IModule module)
    {
        var list = new List<OperationDefinition>();
        if (module is not IOperationDefinitionProvider provider)
            return list;

        await foreach (var o in provider.GetOperationsAsync(CancellationToken.None).ConfigureAwait(false))
            list.Add(o);
        return list;
    }
}

