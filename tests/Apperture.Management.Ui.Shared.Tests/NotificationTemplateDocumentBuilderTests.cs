using Apperture.Management.Ui.Shared;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Shared.Tests;

public sealed class NotificationTemplateDocumentBuilderTests
{
    [Fact]
    public void Build_and_parse_round_trip()
    {
        var json = NotificationTemplateDocumentBuilder.Build(
            "Subject {{integration.id}}",
            "Summary",
            "Body",
            "Open",
            "integration",
            "runs",
            [new NotificationTemplateContentFieldRow { Label = "Status", Value = "{{event.data.evaluationStatus}}" }]);

        NotificationTemplateDocumentBuilder.TryParse(json, out var state).Should().BeTrue();
        state.Subject.Should().Contain("integration.id");
        (state.TargetSource, state.TargetView).Should().Be(("integration", "runs"));
        state.ContentFields.Should().ContainSingle();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_template_that_opens_nothing_has_no_target(string? source)
    {
        var json = NotificationTemplateDocumentBuilder.Build("s", "s", "b", null, source, "runs", []);

        json.Should().NotContain("target");
        NotificationTemplateDocumentBuilder.TryParse(json, out var state).Should().BeTrue();
        state.TargetSource.Should().BeNull();
    }
}
