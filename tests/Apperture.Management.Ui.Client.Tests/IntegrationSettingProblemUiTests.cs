using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Pages.Integrations;
using Apperture.Management.Ui.Client.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>A saved setting that is no longer allowed is shown as it was saved, with the reason beside it.</summary>
public sealed class IntegrationSettingProblemUiTests : GovernancePageTestBase
{
    [Theory]
    [InlineData("String", "Text")]
    [InlineData("Integer", "Number")]
    [InlineData("Boolean", "Toggle")]
    [InlineData("Duration", "Duration")]
    public void The_reason_and_the_saved_text_are_shown_when_the_page_opens(string valueType, string inputKind)
    {
        Grant(Caps() with { CanViewIntegrations = true, CanUpdateIntegrations = true });
        Client.Setup(c => c.GetIntegrationAsync("int-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ItemRead.Found(new IntegrationDto("int-1", "Import", "Test.One", null, "Active", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)));
        Client.Setup(c => c.ListIntegrationSettingsAsync("int-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PlatformSettingResolvedDto(
                "test.rows", "Most rows", "", "Integrations", valueType, inputKind, null, null, "many", "Database", true, false, "AQ==", null, null, null,
                HasPlatformOverride: true, Problem: "Most rows (test.rows) is not usable.")]);

        Services.AddSingleton(new ResourceContextViewState(
            new FakeJsRuntime(), new TestNavigationManager("https://localhost/", "https://localhost/integrations/int-1/settings"), Client.Object, new SessionStateService(Client.Object)));

        var page = Render<IntegrationSettings>(p => p.Add(x => x.IntegrationId, "int-1"));

        page.WaitForAssertion(() => VisibleText(page.Find("body, div")).Should().Contain("Most rows (test.rows) is not usable."));
        page.FindAll("input").Select(i => i.GetAttribute("value")).Append(page.Markup.Contains("Now: <span class=\"font-mono\">many</span>") ? "many" : "")
            .Should().Contain("many", "a control that cannot show this text has it beside it");
    }

    [Fact]
    public void An_unusable_yes_or_no_can_be_set_to_off_in_one_step()
    {
        Grant(Caps() with { CanViewIntegrations = true, CanUpdateIntegrations = true });
        Client.Setup(c => c.GetIntegrationAsync("int-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ItemRead.Found(new IntegrationDto("int-1", "Import", "Test.One", null, "Active", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)));
        var row = new PlatformSettingResolvedDto(
            "test.on", "On", "", "Integrations", "Boolean", "Toggle", null, null, "perhaps", "Database", true, false, "AQ==", null, null, null,
            HasPlatformOverride: true, Problem: "On is not usable.");
        Client.Setup(c => c.ListIntegrationSettingsAsync("int-1", It.IsAny<CancellationToken>())).ReturnsAsync([row]);
        Client.Setup(c => c.SetIntegrationSettingAsync("int-1", "test.on", It.IsAny<UpdatePlatformSettingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(row with { CurrentValue = "false", Problem = null });
        Services.AddSingleton(new ResourceContextViewState(
            new FakeJsRuntime(), new TestNavigationManager("https://localhost/", "https://localhost/integrations/int-1/settings"), Client.Object, new SessionStateService(Client.Object)));

        var page = Render<IntegrationSettings>(p => p.Add(x => x.IntegrationId, "int-1"));
        page.WaitForAssertion(() => page.FindAll("input[type=radio]").Should().HaveCount(2));
        page.FindAll("input[checked]").Should().BeEmpty("neither was saved");
        page.Find("input[type=radio][value=false]").Change("false");
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Save").Click();

        page.WaitForAssertion(() => Client.Invocations
            .Where(i => i.Method.Name == "SetIntegrationSettingAsync")
            .Should().ContainSingle().Which.Arguments.OfType<UpdatePlatformSettingRequest>().Single().Value.Should().Be("false"));
        page.WaitForAssertion(() => page.Markup.Should().NotContain("perhaps"));
    }
}
