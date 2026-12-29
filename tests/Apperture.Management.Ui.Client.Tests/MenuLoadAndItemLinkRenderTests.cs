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
        _menus.GetMiddleDomains().Should().Equal(SectionOwnerConstants.Integrations, SectionOwnerConstants.BusinessData);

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
    public void A_link_that_names_nothing_known_is_plain_text()
    {
        var link = Render<ItemLinkAnchor>(p => p
            .Add(c => c.Link, new ItemLink("invoice", "x1"))
            .AddChildContent("Invoice 9"));

        link.FindAll("a").Should().BeEmpty();
        link.Markup.Should().Contain("Invoice 9");
    }
}
