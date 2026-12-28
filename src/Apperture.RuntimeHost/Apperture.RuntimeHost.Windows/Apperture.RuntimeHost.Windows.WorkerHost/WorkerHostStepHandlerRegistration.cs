using Apperture.Core.Application.Execution;
using Apperture.ModuleSdk.Abstractions;
using Apperture.RuntimePlane.Engine;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Apperture.RuntimeHost.Windows.WorkerHost;

/// <summary>Registers the step handlers of the known modules, and refuses to start a worker whose modules are incomplete.</summary>
public static class WorkerHostStepHandlerRegistration
{
    /// <summary>
    /// Registers <see cref="IStepHandlerRegistry"/>, populated by the registered <see cref="IModule"/> list, and a startup check that
    /// builds it before any other hosted service starts. Without the check the registry would first be built inside the worker's
    /// polling loop, which logs an error and tries again instead of stopping the host.
    /// </summary>
    public static IServiceCollection AddWorkerHostStepHandlers(this IServiceCollection services)
    {
        services.AddSingleton<IStepHandlerRegistry>(sp => Build(sp.GetRequiredService<IEnumerable<IModule>>().ToList()));
        services.AddHostedService<StepHandlerStartupCheck>();
        return services;
    }

    private static StepHandlerRegistry Build(IReadOnlyList<IModule> modules)
    {
        var registry = new StepHandlerRegistry();
        WorkerHostStartupValidation.ValidateModules(modules);

        foreach (var module in modules)
        {
            if (module is IModuleStepHandlerRegistrar registrar)
                registrar.RegisterStepHandlers(new ModuleScopedStepHandlerRegistry(module.GetManifest().Id, registry));
        }

        WorkerHostStartupValidation.ValidateHandlerOwnership(registry, modules);
        return registry;
    }

    /// <summary><see cref="StartingAsync"/> runs for every lifecycle service before any hosted service's StartAsync.</summary>
    private sealed class StepHandlerStartupCheck(IServiceProvider services) : IHostedLifecycleService
    {
        public Task StartingAsync(CancellationToken cancellationToken)
        {
            _ = services.GetRequiredService<IStepHandlerRegistry>();
            return Task.CompletedTask;
        }

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
