using System.Text.RegularExpressions;
using Apperture.Management.Ui.Shared.Models;
using Apperture.Management.Ui.Shared.Navigation;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Shared.Tests;

/// <summary>
/// The trail rules. "/" reads as "inside" and "↪" as "opened from". Each test follows links the way a person does.
/// </summary>
public sealed class NavigationTrailTests
{
    [Fact]
    public void An_item_opened_from_another_item_starts_a_new_context()
    {
        var uri = Open("/integrations", "/integrations/p1", "/integrations/p1/runs", "/runs/r812");

        Trail(uri).Should().Be("Integrations / Integration / Runs ↪ Run");
    }

    [Fact]
    public void An_item_opened_from_its_own_list_stays_inside_the_list()
    {
        Trail(Open("/runs", "/runs/r812")).Should().Be("Integrations / Runs / Run");
        Trail(Open("/runs?status=failed", "/runs/r812")).Should().Be("Integrations / Runs / Run");
    }

    [Fact]
    public void A_list_opened_from_an_item_is_a_new_context_and_its_items_stay_inside_it()
    {
        var list = Open("/integrations/p1", "/runs?integrationId=p1");
        Trail(list).Should().Be("Integrations / Integration ↪ Runs");
        list.Should().StartWith("/runs?integrationId=p1&trail=");

        Trail(Open(list, "/runs/r1")).Should().Be("Integrations / Integration ↪ Runs / Run");
    }

    [Fact]
    public void A_run_of_the_same_kind_opened_from_a_run_is_a_new_context() =>
        Trail(Open("/runs/r1", "/runs/r2")).Should().Be("Integrations / Runs / Run ↪ Run");

    [Fact]
    public void A_launch_form_sits_under_the_item_and_disappears_once_it_led_somewhere()
    {
        var form = Open("/integrations/p1", "/execute?integrationId=p1&kind=procedure");
        Trail(form).Should().Be("Integrations / Integration / Execute");

        Trail(Open(form, "/runs/r813")).Should().Be("Integrations / Integration ↪ Run");
    }

    [Fact]
    public void A_form_inside_an_item_leads_on_from_that_item()
    {
        var form = Open("/integrations/p1/notifications", "/integrations/p1/notifications/definitions/new");
        Trail(form).Should().Be("Integrations / Integration / Notifications / New definition");

        Trail(Open(form, "/config/notifications/definitions/d1"))
            .Should().Be("Integrations / Integration / Notifications ↪ Definition");
    }

    [Theory]
    [InlineData("/schedules/new", "/schedules/s1", "Integrations / Schedules / Schedule")]
    [InlineData("/config/governance/users/new", "/config/governance/users/u1", "Config / Governance / Users / User")]
    [InlineData("/config/contacts/new", "/config/contacts/c1", "Config / Attention / Managed contacts / Contact")]
    public void A_form_that_creates_an_item_leaves_no_trace(string form, string created, string trail) =>
        Trail(Open(form, created)).Should().Be(trail);

    [Fact]
    public void A_notification_that_opens_an_item_is_where_it_was_opened_from() =>
        Trail(Open("/me/notifications", "/runs/r812")).Should().Be("My notifications ↪ Run");

    [Fact]
    public void Pages_and_tabs_of_one_item_never_add_a_context()
    {
        var run = Open("/integrations/p1/runs", "/runs/r1");

        Trail(Open(run, "/runs/r1?tab=timeline")).Should().Be(Trail(run));
        Trail(Open("/integrations/p1", "/integrations/p1/schedules")).Should().Be("Integrations / Integration / Schedules");
    }

    [Fact]
    public void Going_back_to_an_earlier_place_shortens_the_trail()
    {
        var run = Open("/integrations/p1", "/schedules/s1", "/runs/r1");
        Trail(run).Should().Be("Integrations / Integration ↪ Schedule ↪ Run");

        Trail(Open(run, "/schedules/s1")).Should().Be("Integrations / Integration ↪ Schedule");
        Trail(Open(run, "/integrations/p1/connections")).Should().Be("Integrations / Integration / Connections");
    }

    [Fact]
    public void Every_earlier_crumb_opens_with_the_trail_it_had_then()
    {
        var crumbs = Crumbs(Open("/integrations/p1", "/schedules/s1", "/runs/r1"));

        crumbs.Select(c => c.Href).Should().Equal(
            "/integrations",
            "/integrations/p1",
            "/schedules/s1?trail=integration~p1",
            null);
        Trail(crumbs[2].Href!).Should().Be("Integrations / Integration ↪ Schedule");
    }

    [Fact]
    public void Only_the_newest_contexts_are_kept()
    {
        var uri = Open("/integrations/p1", "/runs/r1", "/runs/r2", "/runs/r3", "/runs/r4", "/runs/r5", "/runs/r6");

        var stops = NavigationTrail.Read(uri);
        stops.Should().HaveCount(NavigationTrail.MaxContexts - 1);
        stops.Select(s => s.Id).Should().Equal("r2", "r3", "r4", "r5");
        Trail(uri).Should().Be("Integrations / Runs / Run ↪ Run ↪ Run ↪ Run ↪ Run");
    }

    [Theory]
    [InlineData("/runs/r1", "/runs")]
    [InlineData("/schedules/s1?trail=integration~p1", "/integrations")]
    [InlineData("/runs", "/connections")]
    public void Going_up_to_a_list_or_across_to_another_list_starts_afresh(string from, string list) =>
        Open(from, list).Should().Be(list);

    [Theory]
    [InlineData("https://elsewhere.example/runs/r1")]
    [InlineData("//elsewhere.example/runs/r1")]
    [InlineData("/not-a-page")]
    [InlineData("/not-a-page?x=1")]
    [InlineData("#section")]
    [InlineData("")]
    public void An_address_outside_the_page_list_is_not_changed(string href) =>
        NavigationTrail.Follow("https://app.local/integrations/p1", href).Should().Be(href);

    [Fact]
    public void The_rest_of_an_address_is_kept_and_a_trail_in_it_is_replaced()
    {
        NavigationTrail.Follow("/integrations/p1", "/runs/r1?group=a%20b&trail=run~old&item=1#row")
            .Should().Be("/runs/r1?group=a%20b&item=1&trail=integration~p1#row");
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("unknown_type~x")]
    [InlineData("run~")]
    [InlineData("run~..")]
    [InlineData("run~https%253A%252F%252Fevil.example")]
    [InlineData("run~%252Fevil")]
    [InlineData("page~not.a.page")]
    [InlineData("page~runs~extra~more")]
    [InlineData("page~login")]
    [InlineData("page~execute")]
    [InlineData("page~runs.detail~r9")]
    [InlineData("%00%ff~~~~~")]
    [InlineData("~~~~")]
    public void A_damaged_or_unknown_entry_is_left_out(string entry)
    {
        Trail($"/runs/r1?trail={entry}").Should().Be("Integrations / Runs / Run");
        Trail($"/runs/r1?trail=integration~p1~~{entry}").Should().Be("Integrations / Integration ↪ Run");
    }

    [Fact]
    public void A_place_that_repeats_is_shown_once()
    {
        Trail("/runs/r1?trail=integration~p1~~integration~p1~runs").Should().Be("Integrations / Integration ↪ Run");
        Trail("/runs/r1?trail=integration~p1~~run~r1~~run~r2").Should().Be("Integrations / Integration ↪ Run");
    }

    [Fact]
    public void An_id_the_address_may_not_hold_is_left_out()
    {
        NavigationTrail.Follow("/business-data/customers/a%2Fb", "/runs/r1").Should().Be("/runs/r1");
        Trail(NavigationTrail.Follow("/business-data/customers/a~b", "/runs/r1"))
            .Should().Be("Business Data / Customers / a~b ↪ Run");
    }

    [Fact]
    public void A_name_is_shown_where_it_is_known()
    {
        var uri = Open("/integrations/p1/runs", "/runs/r812");

        Trail(uri, s => s.PageKey == "integrations.detail" && s.Id == "p1" ? ItemName.Known("Payroll import") : null)
            .Should().Be("Integrations / Payroll import / Runs ↪ Run");
    }

    [Fact]
    public void An_item_the_person_may_not_see_shows_its_type_without_a_link_and_so_does_what_is_inside_it()
    {
        var crumbs = Crumbs(
            Open("/integrations/p1/runs", "/runs/r812"),
            s => s.PageKey == "integrations.detail" ? ItemName.Hidden : null);

        crumbs.Select(c => (c.Label, c.IsLinked)).Should().Equal(
            ("Integrations", true), ("Integration", false), ("Runs", false), ("Run", false));
    }

    [Fact]
    public void A_hidden_customer_shows_its_type_and_not_its_key() =>
        Trail("/runs/r1?trail=page~customers.detail~C-100", _ => ItemName.Hidden)
            .Should().Be("Business Data / Customers / Customer ↪ Run");

    [Fact]
    public void A_deleted_item_drops_out_of_the_trail()
    {
        var uri = Open("/integrations/p1", "/schedules/s1", "/runs/r1");

        Trail(uri, s => s.PageKey == "schedules.detail" ? ItemName.Gone : null).Should().Be("Integrations / Integration ↪ Run");
        Trail(uri, _ => ItemName.Gone).Should().Be("Integrations / Runs / Run");
    }

    [Fact]
    public void An_old_customer_address_still_opens_without_its_origin() =>
        Trail("/runs/r1?from=demo-customer&fromKey=C-100").Should().Be("Integrations / Runs / Run");

    /// <summary>A new page without a place in the trail fails here.</summary>
    [Fact]
    public void Every_page_has_a_trail_that_leads_to_its_area()
    {
        NavigationRegistry.Pages.Where(p => !p.HasTrail).Select(p => p.Key)
            .Should().Equal("home", "open", "login", "login.local", "demo.nested-nav", "demo.nested-nav.item");

        foreach (var page in NavigationRegistry.Pages.Where(p => p.HasTrail))
        {
            var crumbs = Crumbs(Regex.Replace(page.RoutePattern, @"\{[^}]+\}", "zz1"));
            crumbs.Should().NotBeEmpty(page.Key);
            crumbs.Should().OnlyContain(c => !string.IsNullOrWhiteSpace(c.Label), page.Key);
            crumbs.SkipLast(1).Should().OnlyContain(c => c.IsLinked, page.Key);

            var shown = NavigationRegistry.Find(page.AliasOf) ?? page;
            if (shown.Domain is { } area)
                crumbs[0].Label.Should().Be(area, page.Key);
        }
    }

    /// <summary>Follows links from page to page, starting at a typed address.</summary>
    private static string Open(string first, params string[] links) =>
        links.Aggregate(first, NavigationTrail.Follow);

    private static List<BreadcrumbItem> Crumbs(string uri, Func<TrailSubject, ItemName?>? nameOf = null)
    {
        var o = ManagementBreadcrumbResolver.ResolveOrientationFromNavigationUri(uri, nameOf);
        return o.Title is null
            ? []
            : [.. o.Parents, new BreadcrumbItem(o.Title, IsCurrent: true) { OpenedFrom = o.OpenedFrom, Subject = o.Subject }];
    }

    private static string Trail(string uri, Func<TrailSubject, ItemName?>? nameOf = null) =>
        string.Concat(Crumbs(uri, nameOf).Select((c, i) => (i == 0 ? "" : c.OpenedFrom ? " ↪ " : " / ") + c.Label));
}
