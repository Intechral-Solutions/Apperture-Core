using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Integration.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Apperture.Core.Application.Integration;

/// <summary>Registers what the integrations of each module are configured with.</summary>
public static class IntegrationConfigurationServiceCollectionExtensions
{
    /// <summary>For a module that is resolved from DI (worker host).</summary>
    public static IServiceCollection AddIntegrationConfigurationBinding<TModule>(this IServiceCollection services)
        where TModule : class, IModule, IIntegrationConfigurationContributor
    {
        services.AddSingleton(sp =>
        {
            var module = sp.GetRequiredService<TModule>();
            return new ModuleIntegrationConfigurationBinding(module.GetManifest().Id, module.GetIntegrationConfiguration());
        });
        return services;
    }

    /// <summary>For a known module instance (management host). A module that declares nothing is skipped.</summary>
    public static void RegisterModuleIntegrationConfiguration(IServiceCollection services, IModule module)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(module);

        if (module is IIntegrationConfigurationContributor contributor)
            services.AddSingleton(new ModuleIntegrationConfigurationBinding(module.GetManifest().Id, contributor.GetIntegrationConfiguration()));
    }
}
