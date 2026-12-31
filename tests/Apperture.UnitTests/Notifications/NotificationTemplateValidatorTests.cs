using Apperture.Core.Application.Notifications;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Domain.Notifications;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Notifications;

public sealed class NotificationTemplateValidatorTests
{
    private readonly NotificationTemplateValidator _sut = NotificationValidationTestHelpers.CreateTemplateValidator();

    [Fact]
    public void Valid_template_passes()
    {
        var result = _sut.Validate(
            NotificationValidationTestHelpers.ValidUserTemplateJson,
            new NotificationTemplateValidationContext([PlatformEventTypes.ScheduleExpectedRunMissing]));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Unknown_variable_fails()
    {
        var template = """
            {
              "schemaVersion": "apperture.notification.template/v1",
              "subject": "{{event._internal}}",
              "summary": "s",
              "bodyText": "b"
            }
            """;
        var result = _sut.Validate(
            template,
            new NotificationTemplateValidationContext([PlatformEventTypes.ScheduleExpectedRunMissing]));
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("https://evil.example/path")]
    [InlineData("//evil.example/path")]
    [InlineData("https://evil.example/{{integration.id}}")]
    [InlineData("/integrations/{{integration.id}}")]
    public void No_address_can_be_stored(string address)
    {
        Issues($$"""{ "actionUrl": "{{address}}" }""").Should().Equal("template.actionUrl");
        Issues($$"""{ "ACTIONURL": "{{address}}" }""").Should().Equal("template.actionUrl");
        Issues($$$"""{ "variants": { "activation": { "actionUrl": "{{{address}}}" } } }""").Should().Equal("variants.activation.actionUrl");
        Issues($$$"""{ "target": { "source": "{{{address}}}" } }""").Should().Equal("template.target.source");
        Issues($$$"""{ "target": { "source": "integration", "view": "{{{address}}}" } }""").Should().Equal("template.target.view");
        Issues($$$"""{ "target": { "source": "integration", "url": "{{{address}}}" } }""").Should().Equal("template.target");
    }

    [Theory]
    [InlineData(PlatformEventTypes.ScheduleExpectedRunMissing, "integration schedule")]
    [InlineData(PlatformEventTypes.ExecutionRunFailed, "run integration")]
    public void A_template_can_only_open_what_its_event_is_about(string eventType, string supplied)
    {
        foreach (var source in NotificationTargetSources.Items)
        {
            var refused = Issues($$$"""{ "target": { "source": "{{{source}}}" } }""", eventType).Contains("template.target.source");
            refused.Should().Be(!supplied.Split(' ').Contains(source), source);
        }
    }

    [Theory]
    [InlineData("""{ "target": { "source": "integration", "view": "schedule-diagnostics" } }""")]
    [InlineData("""{ "target": { "source": "none" } }""")]
    [InlineData("""{ "target": null }""")]
    [InlineData("""{ "target": { "source": "integration" }, "variants": { "resolved": { "target": { "source": "none" } } } }""")]
    public void A_target_is_an_item_of_the_event_or_nothing(string template) => Issues(template).Should().BeEmpty();

    [Theory]
    [InlineData("""{ "target": {} }""", "template.target.source")]
    [InlineData("""{ "target": { "source": "connection" } }""", "template.target.source")]
    [InlineData("""{ "target": { "source": "none", "view": "runs" } }""", "template.target.view")]
    public void A_target_that_names_nothing_known_is_refused(string template, string issue) =>
        Issues(template).Should().Equal(issue);

    /// <summary>The codes of what is wrong with an otherwise valid template that also has these properties.</summary>
    private IEnumerable<string> Issues(string properties, string eventType = PlatformEventTypes.ScheduleExpectedRunMissing)
    {
        var template = """{ "schemaVersion": "apperture.notification.template/v1", "subject": "s", "summary": "s", "bodyText": "b", """
            + properties.TrimStart()[1..];
        return _sut.Validate(template, new NotificationTemplateValidationContext([eventType])).Issues.Select(i => i.Code);
    }
}
