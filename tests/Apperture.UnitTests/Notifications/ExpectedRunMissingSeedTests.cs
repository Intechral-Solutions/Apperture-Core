using Apperture.Core.Application.Notifications;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Notifications;

public sealed class ExpectedRunMissingSeedTests
{
    [Fact]
    public void Built_in_seed_documents_validate()
    {
        var validator = NotificationValidationTestHelpers.CreateRuleValidator();
        var templateValidator = NotificationValidationTestHelpers.CreateTemplateValidator();

        var rule = validator.Validate(
            ExpectedRunMissingNotificationDefinitionSeed.RuleJson,
            new NotificationRuleValidationContext(Apperture.Core.Domain.Notifications.NotificationDefinitionOrigins.PlatformBuiltIn, null, null));
        var template = templateValidator.Validate(
            ExpectedRunMissingNotificationDefinitionSeed.TemplateJson,
            new NotificationTemplateValidationContext(null));

        rule.IsValid.Should().BeTrue(rule.Issues.FirstOrDefault()?.Message);
        template.IsValid.Should().BeTrue(template.Issues.FirstOrDefault()?.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("activation")]
    [InlineData("reminder")]
    [InlineData("resolved")]
    [InlineData("escalation")]
    public void Every_kind_opens_the_schedule_diagnostics_of_the_integration(string? kind)
    {
        NotificationDocumentJson.TryDeserializeTemplate(ExpectedRunMissingNotificationDefinitionSeed.TemplateJson, out var template, out _);

        new NotificationTemplateRenderer().Render(template!, new NotificationRenderContext([]), kind).Target
            .Should().Be(new NotificationTemplateTarget("integration", "schedule-diagnostics"));
    }
}
