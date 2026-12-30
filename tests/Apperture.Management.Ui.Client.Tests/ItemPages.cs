using System.Reflection;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Pages.Attention;
using Apperture.Management.Ui.Client.Services;
using Apperture.Management.Ui.Shared.Options;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>A test that opens item pages. Some of the pages' services can only be released asynchronously.</summary>
public abstract class ItemPageTestContext : BunitContext, IAsyncLifetime
{
    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();
}

/// <summary>Opens a page about one item by its address, through the real client, for a person with every permission.</summary>
internal static class ItemPages
{
    private static readonly Assembly Ui = typeof(AttentionContactGroupDetail).Assembly;

    public static IRenderedComponent<IComponent> Open(BunitContext context, HttpMessageHandler server, string page, string address)
    {
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var capabilities = new Mock<IOperatorCapabilitiesService>();
        capabilities.Setup(c => c.GetCapabilitiesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(EveryCapability());

        context.Services.AddLogging();
        context.Services.AddOptions<ShellUiOptions>();
        context.Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        context.Services.AddAppertureShellServices();
        context.Services.AddItemUnavailable();
        context.Services.AddSingleton<IManagementClient>(
            new ManagementClient(new HttpClient(server) { BaseAddress = new Uri("https://api.example/api/") }));
        context.Services.AddSingleton(capabilities.Object);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo(address);

        var type = Ui.GetTypes().Single(t => t.Name == page && t.GetCustomAttributes<RouteAttribute>().Any());
        return context.Render<IComponent>(builder =>
        {
            builder.OpenComponent(0, type);
            foreach (var (name, value) in RouteValues(type, address))
                builder.AddAttribute(1, name, value);
            builder.CloseComponent();
        });
    }

    private static IEnumerable<(string Name, string Value)> RouteValues(Type type, string address)
    {
        var parts = address.Split('/');
        var template = type.GetCustomAttributes<RouteAttribute>()
            .Select(r => r.Template.Split('/'))
            .First(t => t.Length == parts.Length && t.Zip(parts).All(p => p.First.StartsWith('{') || p.First == p.Second));

        return template.Zip(parts)
            .Where(p => p.First.StartsWith('{'))
            .Select(p => (p.First.Trim('{', '}', '?'), p.Second));
    }

    private static OperatorCapabilitiesDto EveryCapability()
    {
        var constructor = typeof(OperatorCapabilitiesDto).GetConstructors().Single(c => c.GetParameters().Length > 1);
        return (OperatorCapabilitiesDto)constructor.Invoke(
            constructor.GetParameters().Select(p => p.ParameterType == typeof(bool) ? (object)true : null).ToArray());
    }
}
