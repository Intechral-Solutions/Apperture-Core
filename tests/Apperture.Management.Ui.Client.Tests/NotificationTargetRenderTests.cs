using Apperture.Core.Domain.Navigation;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Organisms;
using Apperture.Management.Ui.Client.Pages;
using Apperture.Management.Ui.Client.Pages.Me;
using Apperture.Management.Ui.Client.Services;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>Opening a notification: from the bell, from the inbox and from the link in an email.</summary>
public sealed class NotificationTargetRenderTests : BunitContext
{
    private readonly Mock<IManagementClient> _client = new();

    public NotificationTargetRenderTests()
    {
        _client.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MeResponse("user-1", "test.user", "Test User", [], null, "Local", [], "Set", [], false, null));
        _client.Setup(c => c.GetMyUnreadNotificationCountAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PersonalNotificationUnreadCountDto());
        Services
            .AddItemUnavailable()
            .AddSingleton(_client.Object)
            .AddSingleton(new SessionStateService(_client.Object))
            .AddSingleton(new TopBarMenuCoordinator())
            .AddSingleton(new ShellOrientationService())
            .AddSingleton(Mock.Of<INotificationToastWatcher>())
            .AddSingleton(Mock.Of<IOperatorCapabilitiesService>());
    }

    private BunitNavigationManager Nav => (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();

    private void Receive(ItemLink? target) =>
        _client.Setup(c => c.GetMyNotificationsAsync(
                It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PersonalNotificationInboxItemDto { Id = "n1", NotificationInstanceId = "i1", Subject = "A run failed", Target = target }]);

    private async Task OpenFromBellAsync()
    {
        await Services.GetRequiredService<SessionStateService>().RefreshAsync();
        var menu = Render<PersonalNotificationMenu>();
        menu.Find("button[aria-label=Notifications]").Click();
        menu.WaitForElement("button[data-state]").Click();
    }

    [Fact]
    public async Task The_bell_opens_the_item_and_starts_afresh()
    {
        Receive(new ItemLink("run", "r1"));
        Nav.NavigateTo("/connections");

        await OpenFromBellAsync();

        Nav.Uri.Should().Be("http://localhost/runs/r1");
    }

    [Fact]
    public async Task The_bell_opens_the_inbox_for_a_notification_without_an_item()
    {
        Receive(null);

        await OpenFromBellAsync();

        Nav.Uri.Should().Be("http://localhost/me/notifications");
    }

    [Fact]
    public void The_inbox_opens_the_item_as_opened_from_the_inbox()
    {
        Receive(new ItemLink("integration", "i1", "schedule-diagnostics"));
        Nav.NavigateTo("/me/notifications");
        var inbox = Render<PersonalNotifications>();

        inbox.WaitForElement(".ui-inbox-list__open").Click();

        inbox.WaitForAssertion(() =>
            Nav.Uri.Should().StartWith("http://localhost/integrations/i1/schedule-diagnostics?").And.Contain("trail="));
    }

    [Theory]
    [InlineData("run", "r1", null, "/runs/r1")]
    [InlineData("integration", "i1", "schedule-diagnostics", "/integrations/i1/schedule-diagnostics")]
    [InlineData("integration", "i1", "gone", "/integrations/i1")]
    public void The_link_in_an_email_is_replaced_by_the_items_page(string type, string id, string? view, string expected)
    {
        Open(type, id, view);

        Nav.Uri.Should().Be("http://localhost" + expected);
        Nav.History.Should().ContainSingle().Which.Options.ReplaceHistoryEntry.Should().BeTrue("going back must not return to the link");
    }

    [Theory]
    [InlineData("gone", "r1", null)]
    [InlineData("run", "https://evil.example", null)]
    [InlineData("run", "..", null)]
    [InlineData("run", "r1", "//evil.example")]
    public void A_link_that_names_nothing_known_says_so(string type, string id, string? view)
    {
        var page = Open(type, id, view);

        page.Markup.Should().Contain("This item is no longer available.");
        Nav.History.Should().BeEmpty();
    }

    [Fact]
    public void Nobody_is_sent_back_to_the_link()
    {
        Nav.NavigateTo("/open/run/r1");
        var previous = Services.GetRequiredService<PreviousPageService>();

        Nav.NavigateTo("/runs/r1");

        previous.Href.Should().BeNull();
    }

    private IRenderedComponent<OpenItem> Open(string type, string id, string? view) =>
        Render<OpenItem>(p => p.Add(c => c.Type, type).Add(c => c.Id, id).Add(c => c.View, view));
}
