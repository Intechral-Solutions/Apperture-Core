using Apperture.Core.Application.Notifications;
using Apperture.Core.Domain.Navigation;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Notifications;

public sealed class NotificationTemplateTargetTests
{
    [Theory]
    [InlineData("run", "run~r1")]
    [InlineData("integration", "integration~i1")]
    [InlineData("schedule", "schedule~s1")]
    [InlineData("none", null)]
    [InlineData("connection", null)]
    [InlineData(null, null)]
    public void The_event_supplies_the_id(string? source, string? expected) =>
        (new NotificationTemplateTarget(source).Resolve("r1", "i1", "s1")?.ToCompact()).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a/b")]
    public void Without_a_usable_id_there_is_no_target(string? runId) =>
        new NotificationTemplateTarget("run").Resolve(runId, "i1", "s1").Should().BeNull();

    [Theory]
    [InlineData("activation", "run")]
    [InlineData("reminder", "integration")]
    [InlineData("resolved", "none")]
    public void A_variant_keeps_replaces_or_drops_the_target(string kind, string source)
    {
        NotificationDocumentJson.TryDeserializeTemplate(
            """
            {
              "target": { "source": "run" },
              "variants": {
                "activation": { "subject": "s" },
                "reminder": { "target": { "source": "integration", "view": "runs" } },
                "resolved": { "target": { "source": "none" } }
              }
            }
            """,
            out var template,
            out _);

        new NotificationTemplateRenderer().Render(template!, new NotificationRenderContext([]), kind).Target!.Source.Should().Be(source);
    }

    [Fact]
    public void The_permanent_address_escapes_what_it_holds() =>
        ItemOpenPath.For(new ItemLink("run", "a b%", null)).Should().Be("/open/run/a%20b%25");
}
