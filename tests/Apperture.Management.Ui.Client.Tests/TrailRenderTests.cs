using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Atoms;
using Apperture.Management.Ui.Client.Molecules;
using Apperture.Management.Ui.Client.Services;
using Apperture.Management.Ui.Shared.Models;
using Apperture.Management.Ui.Shared.Navigation;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>What a person sees and hears of the trail, and how the names in it arrive.</summary>
public sealed class TrailRenderTests : BunitContext
{
    private readonly Mock<IManagementClient> _client = new(MockBehavior.Loose);

    public TrailRenderTests()
    {
        Services.AddItemUnavailable();
        Services.AddSingleton(_client.Object);
        Services.AddSingleton<ItemNameService>();
        Services.AddSingleton<ShellOrientationService>();
    }

    private NavigationManager Nav => Services.GetRequiredService<NavigationManager>();

    private static string Text(IRenderedComponent<TopBarOrientation> bar) =>
        string.Join(' ', bar.FindAll("nav .truncate, nav [aria-hidden]")
            .Select(e => e.ClassList.Contains("ui-breadcrumbs__arrow") ? "↪" : e.TextContent.Trim()));

    private void RoleIs(ItemRead<RoleDetailDto> read) =>
        _client.Setup(c => c.GetRoleAsync("r1", It.IsAny<CancellationToken>())).ReturnsAsync(read);

    private static RoleDetailDto Role(string name) => new("r1", name, null, IsSystemRole: false, []);

    [Fact]
    public void The_name_of_an_earlier_item_replaces_its_type_when_it_arrives()
    {
        RoleIs(ItemRead.Found(Role("Night operators")));
        Nav.NavigateTo("/config/governance/users/u1?trail=role~r1");

        var bar = Render<TopBarOrientation>();

        bar.WaitForAssertion(() => Text(bar).Should().Be("Config / Governance / Roles / Night operators ↪ User"));
        bar.FindAll("nav a").Last().GetAttribute("href").Should().Be("/config/governance/roles/r1");
        bar.Find("nav [aria-current=page]").TextContent.Should().Be("User");
    }

    [Fact]
    public void An_item_the_person_may_not_see_stays_a_type_without_a_link()
    {
        RoleIs(ItemRead.Forbidden<RoleDetailDto>());
        Nav.NavigateTo("/config/governance/users/u1?trail=role~r1");

        var bar = Render<TopBarOrientation>();

        bar.WaitForAssertion(() => bar.FindAll("nav a").Select(a => a.TextContent).Should().NotContain("Role"));
        Text(bar).Should().Contain("Role ↪ User");
    }

    [Fact]
    public void A_deleted_item_drops_out()
    {
        RoleIs(ItemRead.Missing<RoleDetailDto>());
        Nav.NavigateTo("/config/governance/users/u1?trail=role~r1");

        var bar = Render<TopBarOrientation>();

        bar.WaitForAssertion(() => Text(bar).Should().Be("Config / Governance / Users / User"));
    }

    [Fact]
    public void A_name_that_could_not_be_read_leaves_the_type_and_the_link()
    {
        _client.Setup(c => c.GetRoleAsync("r1", It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("down"));
        Nav.NavigateTo("/config/governance/users/u1?trail=role~r1");

        var bar = Render<TopBarOrientation>();

        bar.WaitForAssertion(() => _client.Verify(c => c.GetRoleAsync("r1", It.IsAny<CancellationToken>())));
        Text(bar).Should().Be("Config / Governance / Roles / Role ↪ User");
        bar.FindAll("nav a").Last().TextContent.Should().Be("Role");
    }

    [Fact]
    public void A_name_is_read_once_and_again_after_the_person_visited_the_item()
    {
        RoleIs(ItemRead.Found(Role("Before")));
        Nav.NavigateTo("/config/governance/users/u1?trail=role~r1");
        var bar = Render<TopBarOrientation>();
        bar.WaitForAssertion(() => Text(bar).Should().Contain("Before"));

        Nav.NavigateTo("/config/governance/users/u2?trail=role~r1");
        bar.WaitForAssertion(() => Text(bar).Should().Contain("Before"));
        _client.Verify(c => c.GetRoleAsync("r1", It.IsAny<CancellationToken>()), Times.Once);

        RoleIs(ItemRead.Found(Role("After")));
        Nav.NavigateTo("/config/governance/roles/r1");
        bar.WaitForAssertion(() => Text(bar).Should().Be("Config / Governance / Roles / Role"));
        Nav.NavigateTo("/config/governance/users/u1?trail=role~r1");
        bar.WaitForAssertion(() => Text(bar).Should().Contain("After"));
    }

    [Fact]
    public void Two_hidden_items_on_the_same_tab_can_be_shown_together()
    {
        _client.Setup(c => c.GetIntegrationAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ItemRead.Forbidden<IntegrationDto>());
        _client.Setup(c => c.GetConnectionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ItemRead.Failed<ConnectionDto>());
        Nav.NavigateTo("/connections/d?trail=integration~a~connections~~connection~c~~integration~b~connections");
        var bar = Render<TopBarOrientation>();
        bar.WaitForAssertion(() => bar.FindAll("nav a").Should().NotContain(a => a.TextContent == "Integration"));

        bar.Find("button[aria-label='Show earlier places']").Click();

        bar.WaitForAssertion(() => Text(bar)
            .Should().Be("Integrations / Integration / Connections ↪ Connection ↪ Integration / Connections ↪ Connection"));
    }

    [Fact]
    public async Task An_answer_from_before_a_visit_does_not_bring_the_old_name_back()
    {
        var first = new TaskCompletionSource<ItemRead<RoleDetailDto>>();
        _client.Setup(c => c.GetRoleAsync("r1", It.IsAny<CancellationToken>())).Returns(first.Task);
        var names = Services.GetRequiredService<ItemNameService>();
        var role = new TrailSubject("governance.roles.detail", "r1");
        names.Request([role]);

        names.Forget(role);
        first.SetResult(ItemRead.Found(Role("Before")));
        await Task.Yield();
        names.Find(role).Should().BeNull();

        RoleIs(ItemRead.Found(Role("After")));
        names.Request([role]);
        names.Find(role).Should().Be(ItemName.Known("After"));
    }

    /// <summary>A renamed page or a new kind of item would otherwise show its type for ever.</summary>
    [Fact]
    public void Every_kind_of_item_has_a_name_to_read_except_runtimes()
    {
        ItemNameService.NamedPages.Should().OnlyContain(key => NavigationRegistry.Find(key) != null);
        NavigationRegistry.Pages.Where(p => p.ItemType is not null && p.ItemView is null).Select(p => p.Key)
            .Except(ItemNameService.NamedPages)
            .Should().BeEquivalentTo("runtimes.shutdown-requests", "runtimes.shutdown-requests.detail");
    }

    [Fact]
    public void A_screen_reader_hears_opened_from_instead_of_the_arrow()
    {
        var crumbs = Render<ManagementBreadcrumbs>(p => p.Add(x => x.Items,
        [
            new BreadcrumbItem("Integrations", "/integrations"),
            new BreadcrumbItem("Payroll import", "/integrations/p1"),
            new BreadcrumbItem("Run", IsCurrent: true) { OpenedFrom = true },
        ]));

        crumbs.FindAll(".ui-breadcrumbs__sep[aria-hidden=true]").Should().ContainSingle();
        crumbs.FindAll(".ui-breadcrumbs__arrow[aria-hidden=true]").Should().ContainSingle();
        crumbs.FindAll(".sr-only").Select(e => e.TextContent.Trim()).Should().Equal("opened from the previous item:");
        crumbs.FindAll(".ui-breadcrumbs__item--nearest").Should().ContainSingle().Which.TextContent.Should().Contain("Payroll import");
    }

    [Fact]
    public void Earlier_contexts_open_in_place()
    {
        IReadOnlyList<BreadcrumbItem> Items(string last) =>
        [
            new BreadcrumbItem("Integrations", "/integrations"),
            new BreadcrumbItem("Payroll import", "/integrations/p1"),
            new BreadcrumbItem("Nightly", "/schedules/s1") { OpenedFrom = true },
            new BreadcrumbItem(last, IsCurrent: true) { OpenedFrom = true },
        ];
        static IEnumerable<string> Labels(IRenderedComponent<ManagementBreadcrumbs> c) => c.FindAll("li .truncate").Select(e => e.TextContent);

        var crumbs = Render<ManagementBreadcrumbs>(p => p.Add(x => x.Items, Items("Run")));
        Labels(crumbs).Should().Equal("Nightly", "Run");

        crumbs.Find("button[aria-label='Show earlier places']").Click();
        Labels(crumbs).Should().Equal("Integrations", "Payroll import", "Nightly", "Run");
        crumbs.FindAll("button").Should().BeEmpty();
        JSInterop.VerifyFocusAsyncInvoke();

        // The run's own name arrives. The trail stays open.
        crumbs.Render(p => p.Add(x => x.Items, Items("Import payroll")));
        Labels(crumbs).Should().Equal("Integrations", "Payroll import", "Nightly", "Import payroll");

        crumbs.Render(p => p.Add(x => x.Items, Items("Run")).Add(x => x.Address, "/runs/r2"));
        Labels(crumbs).Should().Equal("Nightly", "Run");
    }

    [Fact]
    public void The_shared_link_carries_the_trail_and_follows_a_change_of_trail_on_the_same_page()
    {
        Nav.NavigateTo("/schedules/s1");
        var link = Render<TrailLink>(p => p.Add(x => x.Href, "/runs/r1").AddUnmatched("class", "ui-link").AddChildContent("Run"));
        link.Find("a").GetAttribute("href").Should().Be("/runs/r1?trail=schedule~s1");
        link.Find("a").GetAttribute("class").Should().Be("ui-link");

        Nav.NavigateTo("/schedules/s1?trail=integration~p1");

        link.WaitForAssertion(() => link.Find("a").GetAttribute("href")
            .Should().Be("/runs/r1?trail=integration~p1~~schedule~s1"));
    }

    [Fact]
    public void FollowTo_carries_the_trail_and_can_replace_the_page_it_leaves()
    {
        Nav.NavigateTo("/integrations/p1");
        Nav.FollowTo("/execute?integrationId=p1");
        new Uri(Nav.Uri).PathAndQuery.Should().Be("/execute?integrationId=p1&trail=integration~p1");

        Nav.FollowTo("/runs/r9", replace: true);

        new Uri(Nav.Uri).PathAndQuery.Should().Be("/runs/r9?trail=integration~p1");
        ((BunitNavigationManager)Nav).History.First().Options.ReplaceHistoryEntry.Should().BeTrue();
    }
}
