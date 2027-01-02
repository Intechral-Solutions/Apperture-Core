using System.Text.Json;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Molecules;
using Apperture.Management.Ui.Client.Services;
using Apperture.Management.Ui.Shared;
using Apperture.Shared.Kernel.Inputs;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>The part of the schedule pages that chooses a procedure and asks for its inputs.</summary>
public sealed class ScheduleProcedureFieldsTests : BunitContext
{
    private readonly Mock<IManagementClient> _client = new();
    private int _told;

    public ScheduleProcedureFieldsTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_client.Object);
        Services.AddSingleton(Mock.Of<IOperatorDisplayTimeZone>(z => z.TimeZoneId == "UTC"));
        IntegrationProcedureItemDto[] procedures = [Item("daily", "Daily files", "flow"), Item("trans", "TRANS files", "flow"), Item("other", "Something else", "other-flow")];
        _client.Setup(c => c.GetIntegrationProceduresAsync("int-1", It.IsAny<CancellationToken>())).ReturnsAsync(new IntegrationProcedureListDto(true, procedures));
        _client.Setup(c => c.GetIntegrationProcedureAsync("int-1", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string id, CancellationToken _) => id == "other" ? new IntegrationProcedureDetailDto(
                id, "Asks for nothing", null, null, "workflow", "other-flow", true, [], null, new Dictionary<string, InputStartingValueDto>()) : new IntegrationProcedureDetailDto(
                id, "Procedure " + id, null, null, "workflow", "flow", true, [],
                new InputSpecification("test", 1,
                [
                    new InputField { Name = "name", Type = InputType.Text, Label = "Name", Required = true },
                    new InputField { Name = "rows", Type = InputType.WholeNumber, Label = "Most rows" },
                ]),
                new Dictionary<string, InputStartingValueDto> { ["rows"] = new(JsonSerializer.SerializeToElement(7), "setting") }));
    }

    [Fact]
    public void A_new_schedule_needs_a_procedure_and_then_its_required_inputs()
    {
        var fields = Render<ScheduleProcedureFields>(p => p.Add(c => c.IntegrationId, "int-1"));

        fields.Instance.Problems.Should().Equal("Choose the procedure to run.");
        fields.Find("select").Change("daily");

        fields.Instance.ChosenProcedureId.Should().Be("daily");
        fields.Instance.Problems.Should().ContainSingle().Which.Should().Contain("Name");
        fields.Find("input[type=text]").Input("Ada");

        fields.Instance.Problems.Should().BeEmpty();
        fields.Instance.EnteredInputs.Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Ada" }, "the setting is looked up at each firing");
    }

    /// <summary>The form of the first procedure is gone, so what is missing in it stops nothing.</summary>
    [Fact]
    public async Task Another_procedure_that_asks_for_nothing_can_be_saved()
    {
        var fields = Render<ScheduleProcedureFields>(p => p.Add(c => c.IntegrationId, "int-1"));
        fields.Find("select").Change("daily");
        fields.WaitForElement("#schedule-input-name");

        fields.Find("select").Change("other");

        fields.FindAll("#schedule-input-name").Should().BeEmpty();
        (await fields.InvokeAsync(fields.Instance.TrySendAsync)).Should().BeTrue();
    }

    [Fact]
    public void An_older_schedule_offers_only_the_procedures_that_start_what_it_starts()
    {
        var fields = Render<ScheduleProcedureFields>(p => p.Add(c => c.IntegrationId, "int-1").Add(c => c.TargetDefinitionId, "flow"));

        fields.FindAll("option").Select(o => o.TextContent).Should().Equal("Select…", "Daily files", "TRANS files");
    }

    [Fact]
    public void A_schedule_opened_and_left_alone_has_nothing_to_save()
    {
        var fields = RenderSaved("""{"rows":5,"name":"Ada"}""");

        fields.Instance.ChosenProcedureId.Should().BeNull("the procedure of a schedule cannot be exchanged");
        fields.Instance.ChangedInputs.Should().BeNull();
        fields.Find("#schedule-input-rows").GetAttribute("value").Should().Be("5");
    }

    [Fact]
    public void A_change_names_only_the_input_that_was_changed()
    {
        var fields = RenderSaved("""{"name":"Ada","rows":5}""");

        fields.Find("#schedule-input-rows").Input("");

        fields.Instance.ChangedInputs.Should().BeEquivalentTo(new Dictionary<string, object?> { ["rows"] = null }, "clearing a value returns it to the setting, and the name is not touched");
    }

    /// <summary>Someone who may only manage schedules must still be able to rename this one, so nothing is sent until they ask.</summary>
    [Fact]
    public void A_saved_value_that_the_procedure_no_longer_asks_for_is_named_and_removed_only_on_request()
    {
        var fields = RenderSaved("""{"name":"Ada","nickname":"A"}""");

        fields.Instance.ChangedInputs.Should().BeNull();
        fields.Markup.Should().Contain("no longer asks for these saved values: nickname");
        var told = _told;
        fields.FindAll("button").Single(b => b.TextContent == "Remove them").Click();
        _told.Should().BeGreaterThan(told, "the page has to know that there is something to save");

        fields.Instance.ChangedInputs.Should().BeEquivalentTo(new Dictionary<string, object?> { ["nickname"] = null });
        fields.Markup.Should().Contain("are removed when you save");
    }

    [Fact]
    public void A_saved_value_that_no_longer_fits_is_shown_in_its_field_and_can_go_back_to_the_setting()
    {
        var fields = RenderSaved("""{"name":"Ada","rows":"many"}""");

        fields.Instance.ChangedInputs.Should().BeNull();
        fields.Find("#schedule-input-rows").GetAttribute("value").Should().Be("many");
        fields.FindAll(".text-error").Should().ContainSingle();
        fields.FindAll("button").Single(b => b.TextContent == "Use the setting").Click();

        fields.Instance.ChangedInputs.Should().BeEquivalentTo(new Dictionary<string, object?> { ["rows"] = null });
    }

    [Fact]
    public void Inputs_that_could_not_be_loaded_are_never_saved_over()
    {
        _client.Setup(c => c.GetIntegrationProcedureAsync("int-1", It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("Unreachable."));

        var fields = RenderSaved("""{"name":"Ada"}""");

        fields.Markup.Should().Contain("Unreachable.");
        fields.Instance.EnteredInputs.Should().BeNull();
        fields.Instance.ChangedInputs.Should().BeNull();
    }

    [Theory]
    [InlineData("entered", "Entered when the run was started")]
    [InlineData("schedule", "Saved with the schedule")]
    [InlineData("setting", "From the integration's saved setting")]
    [InlineData("default", "Default")]
    [InlineData("apperture", "Set by Apperture")]
    [InlineData(null, "Source not recorded")]
    public void Each_source_is_shown_in_words(string? source, string words) =>
        ProcedureLaunchOperatorUiHelpers.DescribeInputSource(source).Should().Be(words);

    private IRenderedComponent<ScheduleProcedureFields> RenderSaved(string inputs) => Render<ScheduleProcedureFields>(p => p
        .Add(c => c.IntegrationId, "int-1").Add(c => c.ProcedureId, "daily").Add(c => c.TargetDefinitionId, "flow")
        .Add(c => c.OnChanged, () => _told++)
        .Add(c => c.SavedInputs, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(inputs)));

    private static IntegrationProcedureItemDto Item(string id, string name, string target) => new(id, name, null, null, "workflow", target, true, []);
}
