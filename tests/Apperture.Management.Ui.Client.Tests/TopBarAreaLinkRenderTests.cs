using System.Net;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Molecules;
using Apperture.Management.Ui.Client.Services;
using Apperture.Management.Ui.Shared.Options;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>The trail in the top bar follows the menus the server returned.</summary>
public sealed class TopBarAreaLinkRenderTests : BunitContext
{
    private const string WithIntegrations = """
        {"Integrations":{"items":[{"text":"All Integrations","href":"/integrations"},{"text":"All Runs","href":"/runs"}]}}
        """;

    private const string RunsOnly = """{"Integrations":{"items":[{"text":"All Runs","href":"/runs"}]}}""";

    private readonly StubHttpMessageHandler _http = new();
    private readonly DomainMenuService _menus;

    public TopBarAreaLinkRenderTests()
    {
        _menus = new DomainMenuService(
            new HttpClient(_http) { BaseAddress = new Uri("https://api.example/") },
            Options.Create(new ControlPanelMenuOptions()),
            NullLogger<DomainMenuService>.Instance);
        Services.AddSingleton(_menus);
        Services.AddSingleton<ShellOrientationService>();
        Services.AddSingleton(Mock.Of<IManagementClient>());
        Services.AddSingleton<ItemNameService>();
        Services.GetRequiredService<NavigationManager>().NavigateTo("/runs/r1");
    }

    private static IEnumerable<string?> Links(IRenderedComponent<TopBarOrientation> bar) =>
        bar.FindAll("nav a").Select(a => a.GetAttribute("href"));

    [Theory]
    [InlineData(WithIntegrations, "/integrations")]
    [InlineData(RunsOnly, "/runs")]
    public async Task The_area_link_follows_the_menus_when_they_arrive(string body, string expected)
    {
        _http.Respond("menus", HttpStatusCode.OK, body);
        var bar = Render<TopBarOrientation>();
        Links(bar).Should().Equal("/integrations", "/runs");

        await _menus.LoadMenusAsync();

        bar.WaitForAssertion(() => Links(bar).Should().Equal(expected, "/runs"));
    }

    [Fact]
    public async Task A_bar_shown_after_the_menus_arrived_starts_with_the_right_link()
    {
        _http.Respond("menus", HttpStatusCode.OK, RunsOnly);
        await _menus.LoadMenusAsync();

        Links(Render<TopBarOrientation>()).Should().Equal("/runs", "/runs");
    }

    [Fact]
    public async Task The_area_link_still_follows_the_menus_after_moving_to_another_page()
    {
        _http.Respond("menus", HttpStatusCode.OK, RunsOnly);
        await _menus.LoadMenusAsync();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/runs");
        var bar = Render<TopBarOrientation>();
        Links(bar).Should().Equal("/runs");

        navigation.NavigateTo("/runs/r2");

        bar.WaitForAssertion(() => Links(bar).Should().Equal("/runs", "/runs"));
    }

    [Fact]
    public async Task A_failed_load_keeps_the_links()
    {
        _http.Respond("menus", HttpStatusCode.InternalServerError);
        var bar = Render<TopBarOrientation>();

        await _menus.LoadMenusAsync();
        await bar.InvokeAsync(() => { });

        Links(bar).Should().Equal("/integrations", "/runs");
    }
}
