using Apperture.Core.Domain.Navigation;
using Apperture.Core.Domain.Notifications;
using Apperture.Management.Client;
using Apperture.Management.Ui.Shared.Navigation;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Shared.Tests;

public sealed class NotificationTargetOptionsTests
{
    [Fact]
    public void Only_items_the_event_is_about_are_offered()
    {
        NotificationTargetOptions.Sources(null).Should().BeEmpty();
        NotificationTargetOptions.Sources(Event("integration.id", "schedule.id", "run.definitionId", "integration.displayName"))
            .Should().Equal("integration", "schedule");
        NotificationTargetOptions.Sources(Event("run.id")).Should().Equal("run");
    }

    [Fact]
    public void Every_page_offered_is_a_page_the_link_opens()
    {
        NotificationTargetOptions.Views("integration").Select(v => v.Label).Should().Equal(
            "Configuration", "Connections", "Schedules", "Runs", "Notifications", "Schedule diagnostics");
        NotificationTargetOptions.Views(null).Should().BeEmpty();

        foreach (var source in NotificationTargetSources.Items)
        {
            NavigationLinks.TryResolve(new ItemLink(source, "x1"), out var main).Should().BeTrue(source);
            foreach (var (view, _) in NotificationTargetOptions.Views(source))
            {
                ItemLink.TryCreate(source, "x1", view, out var link).Should().BeTrue(view);
                NavigationLinks.TryResolve(link, out var href).Should().BeTrue(view);
                href.Should().NotBe(main, view);
            }
        }
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("none", null, null)]
    [InlineData("run", null, "Run")]
    [InlineData("integration", "schedule-diagnostics", "Integration, Schedule diagnostics")]
    [InlineData("integration", "gone", "Integration")]
    public void The_preview_says_what_opens(string? source, string? view, string? expected) =>
        NotificationTargetOptions.Describe(source, view).Should().Be(expected);

    [Fact]
    public void Only_the_forwarding_page_uses_the_reserved_prefix()
    {
        NavigationRegistry.Pages.Where(p => (p.RoutePattern + "/").StartsWith(ItemOpenPath.Prefix + "/", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Key).Should().Equal("open");

        foreach (var type in ItemTypes.All)
            NavigationRegistry.Match(ItemOpenPath.For(new ItemLink(type, "x 1")))!.Key.Should().Be("open", type);
        NavigationRegistry.Match(ItemOpenPath.For(new ItemLink("integration", "x1", "runs")))!.Key.Should().Be("open");
    }

    private static PlatformEventCatalogEntryDto Event(params string[] variables) =>
        new("t", "s", "n", null, [], false, false, false, [], variables);
}
