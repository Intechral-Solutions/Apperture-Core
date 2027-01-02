using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Pages.Integrations;
using Apperture.Management.Ui.Client.Services;
using Apperture.Shared.Kernel.Inputs;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>Settings of a module that are divided into groups, and those that hold several values.</summary>
public sealed class IntegrationSettingGroupsUiTests : GovernancePageTestBase
{
    [Fact]
    public void Settings_stand_in_the_groups_and_the_order_of_the_module()
    {
        var page = Open(
            Row("test.a", "Alpha") with { Placement = new InputPlacement("Then", null, 2) },
            Row("test.b", "Beta") with { Placement = new InputPlacement("First", "Why.", 1) },
            Row("test.c", "Gamma") with { Placement = new InputPlacement("First", "Why.", 0) });

        page.FindAll("h3.ui-form-section__title").Select(h => h.TextContent).Should().Equal("First", "Then");
        var panels = page.FindAll(".ui-section-panel").Select(p => p.TextContent).ToList();
        panels[0].Should().Contain("Beta").And.Contain("Gamma").And.NotContain("Alpha");
        panels[0].IndexOf("Gamma", StringComparison.Ordinal).Should().BeLessThan(panels[0].IndexOf("Beta", StringComparison.Ordinal));
        page.Markup.Should().Contain("Why.");
    }

    [Fact]
    public void Settings_without_groups_have_no_titles() =>
        Open(Row("test.a", "Alpha")).FindAll("h3.ui-form-section__title").Should().BeEmpty();

    [Fact]
    public void A_list_is_edited_below_its_name_and_saved_as_a_list()
    {
        var names = Row("test.names", "Names") with
        {
            CurrentValue = """["Ada"]""", Input = new InputField { Name = "test.names", Type = InputType.List, ItemType = InputType.Text, Label = "Names", MaxItems = 2 },
        };
        UpdatePlatformSettingRequest? sent = null;
        Client.Setup(c => c.SetIntegrationSettingAsync("int-1", "test.names", It.IsAny<UpdatePlatformSettingRequest>(), It.IsAny<CancellationToken>()))
            .Callback((string _, string _, UpdatePlatformSettingRequest request, CancellationToken _) => sent = request)
            .ReturnsAsync(names with { CurrentValue = """["Ada","Bob"]""" });
        var page = Open(names);
        page.FindAll("textarea").Should().ContainSingle().Which.GetAttribute("value").Should().Be("Ada");
        Save(page).HasAttribute("disabled").Should().BeTrue();

        page.Find("textarea").Input("Ada\nBob\nCleo");
        page.WaitForAssertion(() => page.Markup.Should().Contain("must have 2 values or fewer."));
        Save(page).HasAttribute("disabled").Should().BeTrue();
        page.Find("textarea").Input(" \n ");
        page.WaitForAssertion(() => Save(page).GetAttribute("title").Should().Be("There is no value to save.", "nothing is saved yet, so Reset is not offered either"));
        Save(page).HasAttribute("disabled").Should().BeTrue("a saved value is taken away with Reset");

        page.Find("textarea").Input("Ada\nBob");
        page.WaitForAssertion(() => Save(page).HasAttribute("disabled").Should().BeFalse());
        Save(page).Click();

        page.WaitForAssertion(() => sent!.Value.Should().Be("""["Ada","Bob"]"""));
    }

    private static AngleSharp.Dom.IElement Save(IRenderedComponent<IntegrationSettings> page) => page.FindAll("button").Single(b => b.TextContent.Trim() == "Save");

    private static PlatformSettingResolvedDto Row(string key, string name) => new(
        key, name, "", "Integrations", "String", "Text", null, null, "", "DefinitionDefault", true, false, null, null, null, null);

    private IRenderedComponent<IntegrationSettings> Open(params PlatformSettingResolvedDto[] rows)
    {
        Grant(Caps() with { CanViewIntegrations = true, CanUpdateIntegrations = true });
        Client.Setup(c => c.GetIntegrationAsync("int-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ItemRead.Found(new IntegrationDto("int-1", "Import", "Test.One", null, "Active", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)));
        Client.Setup(c => c.ListIntegrationSettingsAsync("int-1", It.IsAny<CancellationToken>())).ReturnsAsync(rows);
        Services.AddSingleton(new ResourceContextViewState(
            new FakeJsRuntime(), new TestNavigationManager("https://localhost/", "https://localhost/integrations/int-1/settings"), Client.Object, new SessionStateService(Client.Object)));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/integrations/int-1/settings");
        var page = Render<IntegrationSettings>(p => p.Add(x => x.IntegrationId, "int-1"));
        page.WaitForAssertion(() => page.Markup.Should().Contain(rows[0].DisplayName));
        return page;
    }
}
