using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Pages.Integrations;
using Apperture.Management.Ui.Client.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>Settings that are rarely needed stay closed until the operator opens them, but never hide a change or a problem.</summary>
public sealed class IntegrationAdvancedSettingsUiTests : GovernancePageTestBase
{
    private static readonly PlatformSettingResolvedDto Ordinary = new(
        "test.rows", "Most rows", "", "Integrations", "Integer", "Number", null, null, "5", "DefinitionDefault", true, false, null, null, null, null);

    private static readonly PlatformSettingResolvedDto Limit = new(
        "timeLimit:operation:Test.Act", "Time limit: Act", "", "Integrations", "Duration", "Duration", null, null, "00:30:00", "DefinitionDefault",
        true, false, null, null, null, null, IsAdvanced: true);

    [Fact]
    public void They_are_closed_at_first_and_apart_from_the_others()
    {
        var page = Open(Ordinary, Limit);

        var advanced = page.Find("details.ui-advanced-section");
        advanced.HasAttribute("open").Should().BeFalse();
        advanced.QuerySelector("summary")!.TextContent.Trim().Should().Be("Advanced settings");
        advanced.TextContent.Should().Contain("Time limit: Act").And.NotContain("Most rows");
        page.Find(".ui-section-panel").TextContent.Should().Contain("Most rows").And.NotContain("Time limit");
    }

    [Fact]
    public void The_closed_section_says_that_something_was_changed()
    {
        var page = Open(Ordinary, Limit with { HasPlatformOverride = true, Source = "Database" });

        page.Find("details.ui-advanced-section summary").TextContent.Trim().Should().Be("Advanced settings (1 changed)");
    }

    [Fact]
    public void It_opens_for_a_problem_and_stays_open_once_that_is_solved()
    {
        var faulty = Limit with { HasPlatformOverride = true, Source = "Database", CurrentValue = "soon", Problem = "This is not usable." };
        Client.Setup(c => c.SetIntegrationSettingAsync("int-1", Limit.Key, It.IsAny<UpdatePlatformSettingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(faulty with { CurrentValue = "02:00:00", Problem = null });
        var page = Open(faulty);
        page.Find("details.ui-advanced-section").HasAttribute("open").Should().BeTrue();

        page.Find("details.ui-advanced-section input").Input("02:00:00");
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Save").Click();

        page.WaitForAssertion(() => page.Markup.Should().NotContain("This is not usable."));
        page.Find("details.ui-advanced-section").HasAttribute("open").Should().BeTrue();
    }

    /// <summary>The server takes no empty value, and the help of the setting speaks of leaving it empty.</summary>
    [Fact]
    public void A_saved_value_that_is_cleared_is_not_saved_but_points_to_Reset()
    {
        var page = Open(Limit with { HasPlatformOverride = true, Source = "Database", CurrentValue = "02:00:00" });

        page.Find("details.ui-advanced-section input").Input("");

        page.WaitForAssertion(() => Save().GetAttribute("title").Should().Be("There is no value to save. Use Reset to remove the saved one."));
        Save().HasAttribute("disabled").Should().BeTrue();

        AngleSharp.Dom.IElement Save() => page.FindAll("details.ui-advanced-section button").Single(b => b.TextContent.Trim() == "Save");
    }

    /// <summary>A link that names one setting opens the section it is in, puts the cursor there and says what is wrong.</summary>
    [Fact]
    public void A_page_opened_for_one_setting_leads_to_it()
    {
        var page = Open([Ordinary, Limit], "#" + Uri.EscapeDataString(Limit.Key));

        page.WaitForAssertion(() => page.Find("details.ui-advanced-section").HasAttribute("open").Should().BeTrue());
        JSInterop.Invocations.Should().ContainSingle(i => i.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_page_without_them_has_no_such_section() =>
        Open(Ordinary).FindAll("details.ui-advanced-section").Should().BeEmpty();

    private IRenderedComponent<IntegrationSettings> Open(params PlatformSettingResolvedDto[] rows) => Open(rows, "");

    private IRenderedComponent<IntegrationSettings> Open(PlatformSettingResolvedDto[] rows, string fragment)
    {
        Grant(Caps() with { CanViewIntegrations = true, CanUpdateIntegrations = true });
        Client.Setup(c => c.GetIntegrationAsync("int-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ItemRead.Found(new IntegrationDto("int-1", "Import", "Test.One", null, "Active", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)));
        Client.Setup(c => c.ListIntegrationSettingsAsync("int-1", It.IsAny<CancellationToken>())).ReturnsAsync(rows);
        Services.AddSingleton(new ResourceContextViewState(
            new FakeJsRuntime(), new TestNavigationManager("https://localhost/", "https://localhost/integrations/int-1/settings"), Client.Object, new SessionStateService(Client.Object)));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/integrations/int-1/settings" + fragment);
        var page = Render<IntegrationSettings>(p => p.Add(x => x.IntegrationId, "int-1"));
        page.WaitForAssertion(() => page.Markup.Should().Contain(rows[0].DisplayName));
        return page;
    }
}
