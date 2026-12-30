using Apperture.Management.Ui.Shared.Models;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Shared.Tests;

/// <summary>A trail never links its area to a page the person's own menu leaves out.</summary>
public sealed class BreadcrumbAreaLinksTests
{
    [Theory]
    [InlineData("/runs/r1", "ViewIntegrations", "/integrations")]
    [InlineData("/runs/r1", "", "/runs")]
    [InlineData("/runs", "", "/runs")]
    [InlineData("/schedules/s1", "ManageSchedules", "/runs")]
    [InlineData("/connections/c1", "ViewConnections", "/connections")]
    [InlineData("/connections/c1", "", null)]
    [InlineData("/control/audit", "", "/control/center")]
    [InlineData("/config/inventory", "", "/config")]
    public void The_area_links_to_the_first_page_the_person_may_open(string path, string held, string? expected)
    {
        var menus = DomainMenuCapabilityFilter.Apply(ControlPanelMenuDefinitions.GetDefaultMenus(), held.Split(',').Contains);
        var parents = ManagementBreadcrumbResolver.ResolveOrientation(path).Parents;

        var shown = BreadcrumbAreaLinks.Apply(parents, menus.GetValueOrDefault);

        shown[0].Href.Should().Be(expected);
        shown.Select(p => p.Label).Should().Equal(parents.Select(p => p.Label));
        shown.Skip(1).Should().Equal(parents.Skip(1));
    }

    /// <summary>The addresses before any menu is applied, which are also the ones shown while the menus load.</summary>
    [Theory]
    [InlineData("/runs", "Integrations=/integrations")]
    [InlineData("/runs/r1", "Integrations=/integrations;Runs=/runs")]
    [InlineData("/schedules", "Integrations=/integrations")]
    [InlineData("/schedules/new", "Integrations=/integrations;Schedules=/schedules")]
    [InlineData("/schedules/s1", "Integrations=/integrations;Schedules=/schedules")]
    [InlineData("/connections", "Services=/connections")]
    [InlineData("/connections/new", "Services=/connections;Connections=/connections")]
    [InlineData("/connections/c1", "Services=/connections;Connections=/connections")]
    public void The_trail_names_and_links_every_parent(string path, string expected)
    {
        var parents = ManagementBreadcrumbResolver.ResolveOrientation(path).Parents;

        string.Join(';', parents.Select(p => $"{p.Label}={p.Href}")).Should().Be(expected);
    }

    [Fact]
    public void A_trail_that_does_not_start_with_an_area_is_unchanged()
    {
        IReadOnlyList<BreadcrumbItem> parents = [new("Account", "/account")];

        BreadcrumbAreaLinks.Apply(parents, _ => null).Should().BeSameAs(parents);
        BreadcrumbAreaLinks.Apply([], _ => null).Should().BeEmpty();
    }
}
