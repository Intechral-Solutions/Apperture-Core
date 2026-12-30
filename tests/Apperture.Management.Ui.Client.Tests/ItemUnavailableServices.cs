using Apperture.Management.Ui.Client.Services;
using Apperture.Management.Ui.Shared.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>What the shared "this item cannot be shown" message needs, for tests that render an item page.</summary>
internal static class ItemUnavailableServices
{
    public static IServiceCollection AddItemUnavailable(this IServiceCollection services, HttpMessageHandler? menus = null) =>
        services
            .AddSingleton(new DomainMenuService(
                new HttpClient(menus ?? new StubHttpMessageHandler()) { BaseAddress = new Uri("https://api.example/") },
                Options.Create(new ControlPanelMenuOptions()),
                NullLogger<DomainMenuService>.Instance))
            .AddSingleton<PreviousPageService>();
}
