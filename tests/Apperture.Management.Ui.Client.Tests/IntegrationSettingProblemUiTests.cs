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
            .ReturnsAsync(new IntegrationDto("int-1", "Import", "Test.One", null, "Active", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        Client.Setup(c => c.ListIntegrationSettingsAsync("int-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PlatformSettingResolvedDto(
                "test.rows", "Most rows", "", "Integrations", valueType, inputKind, null, null, "many", "Database", true, false, "AQ==", null, null, null,
                HasPlatformOverride: true, Problem: "Most rows (test.rows) is not usable.")]);

        Services.AddSingleton(new ResourceContextViewState(
            new FakeJsRuntime(), new TestNavigationManager("https://localhost/", "https://localhost/integrations/int-1/settings"), Client.Object, new SessionStateService(Client.Object)));

        var page = Render<IntegrationSettings>(p => p.Add(x => x.IntegrationId, "int-1"));

        page.WaitForAssertion(() => VisibleText(page.Find("body, div")).Should().Contain("Most rows (test.rows) is not usable."));
        page.FindAll("input[type=checkbox], input[type=number]").Should().BeEmpty("they cannot show this text");
        page.FindAll("input, select").Select(i => i.GetAttribute("value")).Should().Contain("many");
    }
}
