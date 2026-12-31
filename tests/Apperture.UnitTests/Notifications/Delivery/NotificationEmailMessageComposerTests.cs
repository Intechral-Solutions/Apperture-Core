using Apperture.Core.Application.Notifications.Delivery;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Notifications.Delivery;

public sealed class NotificationEmailMessageComposerTests
{
    [Fact]
    public void The_button_and_the_plain_text_hold_the_address()
    {
        var message = NotificationEmailMessageComposer.Compose(
            new NotificationEmailComposeInput(
                Subject: "[Apperture] Attention: expected_run_missing (int-1)",
                Summary: "Expected run missing for Campus Nexus",
                BodyText: "Integration: Campus Nexus (int-1)\nCondition: expected_run_missing\n",
                BodyHtml: null,
                ActionText: "Review schedule diagnostics",
                ActionUrl: "https://mgmt.example.com/open/integration/int-1/schedule-diagnostics",
                IntegrationDisplayName: "Campus Nexus",
                IntegrationId: "int-1",
                OccurredAtUtc: "2026-07-02 12:00:00"));

        message.PlainTextBody.Should().Contain("https://mgmt.example.com/open/integration/int-1/schedule-diagnostics");
        message.HtmlBody.Should().Contain("https://mgmt.example.com/open/integration/int-1/schedule-diagnostics");
        message.HtmlBody.Should().Contain("Review schedule diagnostics");
        message.HtmlBody.Should().Contain("Campus Nexus");
    }

    [Fact]
    public void Plain_text_fallback_is_present_when_html_is_generated()
    {
        var message = NotificationEmailMessageComposer.Compose(
            new NotificationEmailComposeInput(
                Subject: "Subject",
                Summary: "Summary",
                BodyText: "Operator details",
                BodyHtml: null,
                ActionText: null,
                ActionUrl: null));

        message.PlainTextBody.Should().Be("Operator details");
        message.HtmlBody.Should().NotBeNullOrWhiteSpace();
        message.HtmlBody.Should().Contain("Operator details");
    }
}
