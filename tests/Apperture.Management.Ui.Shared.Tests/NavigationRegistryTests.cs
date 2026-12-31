using System.Text.RegularExpressions;
using Apperture.Core.Domain.Navigation;
using Apperture.Management.Ui.Shared.Navigation;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Shared.Tests;

public sealed class NavigationRegistryTests
{
    private static readonly string[] CapabilityTokens = typeof(DomainMenuCapabilityTokens)
        .GetFields()
        .Where(f => f.IsLiteral)
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToArray();

    [Fact]
    public void Keys_and_addresses_are_unique()
    {
        NavigationRegistry.Pages.Select(p => p.Key)
            .Concat(NavigationRegistry.Groups.Select(g => g.Key))
            .Should().OnlyHaveUniqueItems();
        NavigationRegistry.Pages.Select(p => p.RoutePattern.ToLowerInvariant()).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Every_page_has_a_title_a_known_icon_and_a_known_area_or_none()
    {
        foreach (var page in NavigationRegistry.Pages)
        {
            page.Title.Should().NotBeNullOrWhiteSpace(page.Key);
            Enum.IsDefined(page.Icon).Should().BeTrue(page.Key);
            if (page.Domain is not null)
                NavigationRegistry.Domains.Should().Contain(page.Domain, page.Key);
        }
    }

    [Fact]
    public void Areas_are_the_known_rail_domains_and_each_has_a_landing_page()
    {
        NavigationRegistry.Domains.Should().BeEquivalentTo(SectionOwnerConstants.KnownRailDomains);
        foreach (var domain in NavigationRegistry.Domains)
        {
            var candidates = NavigationRegistry.Pages
                .Where(p => p.Domain == domain && p.DomainDefaultOrder is not null)
                .ToList();
            candidates.Should().NotBeEmpty(domain);
            candidates.Select(p => p.DomainDefaultOrder).Should().OnlyHaveUniqueItems(domain);
            candidates.Should().OnlyContain(p => p.Menu != null && !p.RoutePattern.Contains('{'), domain);
        }
    }

    [Fact]
    public void Breadcrumb_parents_exist_and_never_form_a_loop()
    {
        foreach (var page in NavigationRegistry.Pages)
        {
            var seen = new HashSet<string> { page.Key };
            for (var parent = page.BreadcrumbParent; parent is not null; parent = NavigationRegistry.Find(parent)!.BreadcrumbParent)
            {
                NavigationRegistry.Find(parent).Should().NotBeNull("'{0}' is a parent of '{1}'", parent, page.Key);
                seen.Add(parent).Should().BeTrue("'{0}' repeats above '{1}'", parent, page.Key);
            }
        }
    }

    [Fact]
    public void Breadcrumb_parents_agree_with_the_trail_shown()
    {
        foreach (var page in NavigationRegistry.Pages.Where(p => p.HasTrail && p.BreadcrumbParent is not null))
        {
            var parents = ManagementBreadcrumbResolver.ResolveOrientation(SamplePath(page.RoutePattern)).Parents;
            var shown = NavigationRegistry.Find(page.AliasOf) ?? page;

            // A heading such as "Attention" is not a page. It sits between the page and its container.
            var container = shown.BreadcrumbHeading is null ? parents[^1] : parents[^2];
            NavigationRegistry.Match(container.Href!)!.Key.Should().Be(shown.BreadcrumbParent, page.Key);
        }
    }

    [Fact]
    public void Only_these_pages_stand_at_the_top_of_a_trail() =>
        NavigationRegistry.Pages.Where(p => p.HasTrail && p.AliasOf is null && p.BreadcrumbParent is null).Select(p => p.Key)
            .Should().BeEquivalentTo(
                [
                    PageKeys.ControlCenter, PageKeys.Integrations, PageKeys.Connections, "business-data", "config",
                    "account", "account.verify-email", "account.setup-password", "account.reset-password",
                    "account.forgot-password", "my-notifications", "access-request",
                ],
                "a new page needs a BreadcrumbParent, unless nothing contains it");

    [Fact]
    public void A_heading_in_the_trail_is_the_one_in_the_menu()
    {
        foreach (var page in NavigationRegistry.Pages.Where(p => p.BreadcrumbHeading is not null))
        {
            NavigationRegistry.FindGroup(page.BreadcrumbHeading).Should().NotBeNull(page.Key);
            page.Menu!.Parent.Should().Be(page.BreadcrumbHeading, page.Key);
        }
    }

    [Fact]
    public void Menu_entries_state_a_known_capability_and_sit_under_an_entry_of_the_same_area()
    {
        var entries = NavigationRegistry.Pages.Where(p => p.Menu is not null)
            .Select(p => (p.Key, p.Domain, Menu: p.Menu!))
            .Concat(NavigationRegistry.Groups.Select(g => (g.Key, Domain: (string?)g.Domain, g.Menu)))
            .ToList();

        foreach (var (key, domain, menu) in entries)
        {
            domain.Should().NotBeNull(key);
            if (menu.Capability != MenuPlacement.SignedInOnly)
                CapabilityTokens.Should().Contain(menu.Capability, key);
            if (menu.Parent is not null)
                entries.Should().Contain(e => e.Key == menu.Parent && e.Domain == domain, key);
        }

        entries.Select(e => (e.Domain, e.Menu.Parent, e.Menu.Order)).Should().OnlyHaveUniqueItems();
        entries.Should().HaveCount(CountMenuItems(), "every entry must be reachable from the top of its menu");
    }

    [Fact]
    public void Groups_lead_to_a_page_of_the_same_area()
    {
        foreach (var group in NavigationRegistry.Groups)
            NavigationRegistry.Find(group.LandingPage)!.Domain.Should().Be(group.Domain, group.Key);
    }

    [Fact]
    public void Old_addresses_name_a_current_page_with_the_same_title_and_are_in_no_menu()
    {
        foreach (var alias in NavigationRegistry.Pages.Where(p => p.AliasOf is not null))
        {
            var current = NavigationRegistry.Find(alias.AliasOf);
            current.Should().NotBeNull(alias.Key);
            current!.AliasOf.Should().BeNull(alias.Key);
            alias.Title.Should().Be(current.Title, alias.Key);
            alias.Menu.Should().BeNull(alias.Key);
        }
    }

    [Fact]
    public void Every_address_matches_its_own_page()
    {
        foreach (var page in NavigationRegistry.Pages)
        {
            var match = NavigationRegistry.Match(SamplePath(page.RoutePattern));
            match.Should().NotBeNull(page.Key);
            match!.Key.Should().Be(page.Key);
        }
    }

    [Theory]
    [InlineData("/config/governance/users/new", "governance.users.new")]
    [InlineData("/config/governance/users/someone", "governance.users.detail")]
    [InlineData("/CONFIG/Contacts", "contacts")]
    [InlineData("/config/contacts/", "contacts")]
    [InlineData("/config/contacts/c1", "contacts.detail")]
    [InlineData("/runs/r1?item=x#y", "runs.detail")]
    [InlineData("/demo/nested-nav", "demo.nested-nav")]
    [InlineData("/demo/nested-nav/a/b/c", "demo.nested-nav.item")]
    public void Literal_segments_win_and_case_and_query_do_not_matter(string path, string key) =>
        NavigationRegistry.Match(path)!.Key.Should().Be(key);

    [Theory]
    [InlineData("/modules/a/b/c", "modules.detail")]
    [InlineData("/runs/r1/unknown", "runs.detail")]
    public void An_address_below_a_page_belongs_to_that_page(string path, string key)
    {
        NavigationRegistry.Match(path).Should().BeNull();
        NavigationRegistry.MatchNearest(path)!.Key.Should().Be(key);
    }

    [Fact]
    public void An_unknown_address_belongs_to_nothing() =>
        NavigationRegistry.MatchNearest("/not-a-page/at-all").Should().BeNull();

    /// <summary>These addresses have no page. Before the page list, some prefixes still lit an area.</summary>
    [Theory]
    [InlineData("/dashboard/unknown", "Control Center")]
    [InlineData("/control", "")]
    [InlineData("/control/x", "")]
    [InlineData("/runtimes/x", "")]
    [InlineData("/operations/x", "")]
    [InlineData("/workflows/x", "")]
    [InlineData("/attention", "")]
    [InlineData("/attention/x", "")]
    public void An_address_without_a_page_takes_the_area_of_the_page_above_it_or_none(string path, string area)
    {
        var menus = ControlPanelMenuDefinitions.GetDefaultMenus();
        NavigationRegistry.Match(path).Should().BeNull();
        RouteToSectionResolver.Resolve(path, menus.GetValueOrDefault, menus.Keys).Should().Be(area);
    }

    [Fact]
    public void Every_item_kind_has_one_main_page_and_each_view_one_page()
    {
        var itemPages = NavigationRegistry.Pages.Where(p => p.ItemType is not null).ToList();

        itemPages.Where(p => p.ItemView is null).Select(p => p.ItemType).Should().BeEquivalentTo(ItemTypes.All);
        itemPages.Select(p => (p.ItemType, p.ItemView)).Should().OnlyHaveUniqueItems();
        foreach (var page in itemPages)
        {
            page.AliasOf.Should().BeNull(page.Key);
            var parameters = page.RoutePattern.Count(c => c == '{');
            parameters.Should().Be(page.ItemType == ItemTypes.ShutdownRequest ? 2 : 1, "'{0}' must need only the item's id", page.Key);
            var id = parameters == 2 ? ItemLink.NestedId("x1", "7") : "x1";
            ItemLink.TryCreate(page.ItemType, id, page.ItemView, out var link).Should().BeTrue(page.Key);
            NavigationLinks.TryResolve(link, out _).Should().BeTrue(page.Key);
        }
    }

    [Fact]
    public void Every_linkable_page_key_is_a_page_without_parameters()
    {
        foreach (var key in typeof(PageKeys).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!))
            NavigationLinks.TryResolve(new PageLink(key), out _).Should().BeTrue(key);
    }

    [Theory]
    [InlineData("/config/platform-settings", "Platform settings")]
    [InlineData("/config/developer", "Developer & internal")]
    [InlineData("/config/governance/roles/new", "New")]
    [InlineData("/access-request", "Request access")]
    public void Pages_the_trail_rules_missed_or_mislabelled_take_their_title_from_the_list(string path, string title) =>
        ManagementBreadcrumbResolver.ResolveOrientation(path).Title.Should().Be(title);

    private static string SamplePath(string pattern) => Regex.Replace(pattern, @"\{[^}]+\}", "zz1");

    private static int CountMenuItems()
    {
        return NavigationRegistry.BuildMenus().Values.Sum(m => Count(m.Items));

        static int Count(IEnumerable<Models.DomainMenuItem>? items) => items?.Sum(i => 1 + Count(i.Children)) ?? 0;
    }
}
