using Apperture.Management.Ui.Shared.Models;
using Apperture.Management.Ui.Shared.Navigation;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Shared.Tests;

public sealed class ItemListEntryTests
{
    private static DomainMenu? Menu(string domain) => domain switch
    {
        SectionOwnerConstants.Integrations => new DomainMenu
        {
            Items =
            [
                new DomainMenuItem { Text = "Integrations", Href = "/integrations" },
                new DomainMenuItem { Text = "All Runs", Href = "/runs" },
            ],
        },
        SectionOwnerConstants.Config => new DomainMenu
        {
            Items =
            [
                new DomainMenuItem
                {
                    Text = "System",
                    Children = [new DomainMenuItem { Text = "Components", Children = [new DomainMenuItem { Text = "Modules", Href = "/modules" }] }],
                },
            ],
        },
        _ => null,
    };

    [Theory]
    [InlineData("/runs/r1", "/runs")]
    [InlineData("/integrations/i1", "/integrations")]
    [InlineData("/integrations/i1/runs", "/integrations")]
    [InlineData("/integrations/i1/notifications/definitions/new", "/integrations")]
    [InlineData("/modules/m1", "/modules")]
    public void An_items_list_is_the_nearest_menu_page_above_it(string path, string expected) =>
        ItemListEntry.Find(path, Menu)!.Href.Should().Be(expected);

    [Theory]
    [InlineData("/schedules/s1")]
    [InlineData("/connections/c1")]
    [InlineData("/nowhere/at/all")]
    public void A_list_outside_the_persons_menu_is_not_offered(string path) =>
        ItemListEntry.Find(path, Menu).Should().BeNull();
}
