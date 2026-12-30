using Apperture.ControlPlane.Security;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Scheduling;
using Apperture.ModuleSdk.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Apperture.TestSupport.Launch;

/// <summary>The real launch check over the given modules. Without modules nothing declares inputs, so every value passes.</summary>
internal static class TestLaunchInputs
{
    public static ILaunchInputService For(params IModule[] modules) => For(new SavedTestSettings(), modules);

    public static ILaunchInputService For(IIntegrationSettingsResolver settings, params IModule[] modules) =>
        new LaunchInputService(new ProcedureRegistryService(modules), new OperationRegistryService(modules), settings);
}

/// <summary>What the schedule dispatcher needs to work out the values of a run.</summary>
internal static class TestLaunchInputRegistration
{
    public static IServiceCollection AddTestLaunchInputs(this IServiceCollection services, SavedTestSettings? settings = null)
    {
        services.TryAddSingleton<IOperationRegistryService>(sp => new OperationRegistryService(sp.GetServices<IModule>()));
        services.TryAddSingleton<IIntegrationSettingsResolver>(settings ?? new SavedTestSettings());
        services.TryAddScoped<ILaunchInputService, LaunchInputService>();
        return services;
    }
}

/// <summary>Settings that are saved for every integration a test asks about.</summary>
internal sealed class SavedTestSettings : IIntegrationSettingsResolver
{
    private readonly Dictionary<string, PlatformSettingResolvedValue> _values = new(StringComparer.Ordinal);

    public SavedTestSettings With(string key, object value, PlatformSettingValueSource source = PlatformSettingValueSource.Database, string? problem = null, bool isSensitive = false)
    {
        _values[key] = new PlatformSettingResolvedValue
        {
            Key = key,
            DisplayName = key,
            Description = "",
            Category = default,
            ValueType = default,
            InputKind = default,
            CurrentValue = value,
            Source = source,
            Problem = problem,
            IsSensitive = isSensitive,
        };
        return this;
    }

    public Task<IReadOnlyList<PlatformSettingResolvedValue>> ListResolvedAsync(string integrationId, string moduleId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PlatformSettingResolvedValue>>([.. _values.Values]);

    public Task<PlatformSettingResolvedValue?> GetResolvedAsync(string integrationId, string moduleId, string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(_values.GetValueOrDefault(key));
}

/// <summary>Accepts every schedule as it is, for tests about something other than what a schedule may start.</summary>
internal sealed class AnyScheduleMayStart : IScheduleLaunchRules
{
    public ValueTask<ScheduleDefinition> AcceptAsync(ScheduleDefinition proposed, bool isNew, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(proposed);
}
