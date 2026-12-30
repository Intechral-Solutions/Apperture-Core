using System.Net;
using Apperture.Core.Domain.Navigation;
using Apperture.Management.Ui.Client.Atoms;
using Apperture.Management.Ui.Client.Organisms;
using Apperture.Management.Ui.Client.Services;
using Apperture.Management.Ui.Shared;
using Apperture.Management.Ui.Shared.Options;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>
/// The menu shows only what the server returned. A failed load offers Retry instead of the unfiltered platform menu.
/// </summary>
public sealed class MenuLoadAndItemLinkRenderTests : BunitContext
{
    private const string ServerMenu = """{"Control Center":{"items":[{"text":"Runs","href":"/runs"}]},"Config":{"items":[]}}""";

    /// <summary>Holds the same rail areas as before the first load, so only the entries are new.</summary>
    private const string MenuWithEveryArea = """
        {"Control Center":{"items":[{"text":"Control Center","href":"/control/center"}]},
         "Integrations":{"items":[{"text":"All Runs","href":"/runs"}]},
         "Services":{"items":[{"text":"All Connections","href":"/connections"}]},
         "Business Data":{"items":[{"text":"Collections","href":"/business-data"}]},
         "Config":{"items":[]}}
        """;

    private readonly StubHttpMessageHandler _http = new();
    private readonly DomainMenuService _menus;

    public MenuLoadAndItemLinkRenderTests()
    {
        _menus = new DomainMenuService(
            new HttpClient(_http) { BaseAddress = new Uri("https://api.example/") },
            Options.Create(new ControlPanelMenuOptions()),
            NullLogger<DomainMenuService>.Instance);
        Services.AddSingleton(_menus);
    }

    private IRenderedComponent<ControlPanel> RenderPanel() =>
        Render<ControlPanel>(p => p
            .Add(c => c.IsOpen, true)
            .Add(c => c.DomainName, SectionOwnerConstants.ControlCenter)
            .Add(c => c.MenuVersion, _menus.Version));

    [Fact]
    public void Before_the_first_load_the_areas_are_known_but_no_entry_is_shown()
    {
        _menus.GetMiddleDomains().Should().Equal(
            SectionOwnerConstants.Integrations, SectionOwnerConstants.Services, SectionOwnerConstants.BusinessData);

        var panel = RenderPanel();

        panel.Markup.Should().Contain("Loading");
        panel.FindAll("li").Should().BeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "not json")]
    public async Task A_failed_load_shows_retry_and_no_entries(HttpStatusCode status, string body)
    {
        _http.Respond("menus", status, body);

        await _menus.LoadMenusAsync();
        var panel = RenderPanel();

        _menus.LoadFailed.Should().BeTrue();
        _menus.WhenFetchedAsync().IsCompleted.Should().BeTrue("pages wait for the attempt, not for its success");
        panel.Markup.Should().Contain("The menu could not be loaded.");
        panel.FindAll("li").Should().BeEmpty();
        panel.Markup.Should().NotContain("Audit");
        panel.Find("a").GetAttribute("href").Should().Be(ShellSectionRoutes.ControlCenterHome);
    }

    [Fact]
    public async Task Retry_loads_the_menu_and_tells_the_rail()
    {
        _http.Respond("menus", HttpStatusCode.InternalServerError);
        await _menus.LoadMenusAsync();
        var panel = RenderPanel();
        var changes = 0;
        _menus.Changed += () => changes++;
        _http.Respond("menus", HttpStatusCode.OK, ServerMenu);

        await panel.InvokeAsync(() => panel.Find("button.ui-toolbar-btn").Click());

        panel.WaitForAssertion(() => panel.Find("li a").GetAttribute("href").Should().Be("/runs"));
        _menus.LoadFailed.Should().BeFalse();
        changes.Should().Be(1);
    }

    private IRenderedComponent<NavRail> RenderRail(bool panelOpen)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/runs");
        return Render<NavRail>(p => p.Add(c => c.IsControlPanelOpen, panelOpen));
    }

    [Fact]
    public async Task A_panel_opened_during_the_first_load_shows_the_entries_when_they_arrive()
    {
        var gate = new TaskCompletionSource();
        _http.RespondWhen("menus", gate, HttpStatusCode.OK, MenuWithEveryArea);
        var load = _menus.LoadMenusAsync();
        var rail = RenderRail(panelOpen: true);
        rail.Find("#control-panel").TextContent.Should().Contain("Loading");

        gate.SetResult();
        await load;

        rail.WaitForAssertion(() => rail.Find("#control-panel li a").GetAttribute("href").Should().Be("/runs"));
    }

    [Fact]
    public async Task An_open_panel_shows_a_failed_load_and_then_the_entries_after_retry()
    {
        _http.Respond("menus", HttpStatusCode.InternalServerError);
        var rail = RenderRail(panelOpen: true);

        await _menus.LoadMenusAsync();
        rail.WaitForAssertion(() => rail.Find("#control-panel").TextContent.Should().Contain("The menu could not be loaded."));

        _http.Respond("menus", HttpStatusCode.OK, MenuWithEveryArea);
        await rail.InvokeAsync(() => rail.Find("#control-panel button.ui-toolbar-btn").Click());

        rail.WaitForAssertion(() => rail.Find("#control-panel li a").GetAttribute("href").Should().Be("/runs"));
    }

    [Fact]
    public async Task A_closed_panel_and_the_same_areas_do_not_redraw_the_rail()
    {
        _http.Respond("menus", HttpStatusCode.OK, MenuWithEveryArea);
        var rail = RenderRail(panelOpen: false);
        var told = new TaskCompletionSource();
        _menus.Changed += told.SetResult;
        var renders = rail.RenderCount;

        await _menus.LoadMenusAsync();
        await told.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await rail.InvokeAsync(() => { });

        rail.RenderCount.Should().Be(renders);
    }

    [Fact]
    public async Task A_loaded_menu_is_not_requested_again()
    {
        _http.Respond("menus", HttpStatusCode.OK, ServerMenu);

        await _menus.LoadMenusAsync();
        await _menus.LoadMenusAsync();

        _http.Count("menus").Should().Be(1);
    }

    [Fact]
    public void An_item_link_renders_the_shared_link()
    {
        var link = Render<ItemLinkAnchor>(p => p
            .Add(c => c.Link, new ItemLink(ItemTypes.Run, "r1"))
            .AddChildContent("Run 812"));

        link.Find("a").GetAttribute("href").Should().Be("/runs/r1");
        link.Find("a").TextContent.Should().Be("Run 812");
    }

    [Fact]
    public void A_caller_cannot_replace_the_address_of_an_item_link()
    {
        var link = Render<ItemLinkAnchor>(p => p
            .Add(c => c.Link, new ItemLink(ItemTypes.Run, "r1"))
            .AddUnmatched("href", "https://elsewhere.example")
            .AddUnmatched("data-test", "run"));

        link.Find("a").GetAttribute("href").Should().Be("/runs/r1");
        link.Find("a").GetAttribute("data-test").Should().Be("run");
    }

    [Fact]
    public void A_link_that_names_nothing_known_is_plain_text()
    {
        var link = Render<ItemLinkAnchor>(p => p
            .Add(c => c.Link, new ItemLink("invoice", "x1"))
            .AddChildContent("Invoice 9"));

        link.FindAll("a").Should().BeEmpty();
        link.Markup.Should().Contain("Invoice 9");
    }
}
