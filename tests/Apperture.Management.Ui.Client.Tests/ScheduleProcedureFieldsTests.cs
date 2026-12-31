using System.Text.Json;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Molecules;
using Apperture.Management.Ui.Shared;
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

    public ScheduleProcedureFieldsTests()
    {
        Services.AddSingleton(_client.Object);
        IntegrationProcedureItemDto[] procedures = [Item("daily", "Daily files", "flow"), Item("trans", "TRANS files", "flow"), Item("other", "Something else", "other-flow")];
        _client.Setup(c => c.GetIntegrationProceduresAsync("int-1", It.IsAny<CancellationToken>())).ReturnsAsync(new IntegrationProcedureListDto(true, procedures));
        _client.Setup(c => c.GetIntegrationProcedureAsync("int-1", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string id, CancellationToken _) => new IntegrationProcedureDetailDto(
                id, "Procedure " + id, null, null, "workflow", "flow", true, [],
                [
                    new("name", "string", true, null, null, null, null, null, "Name", null),
                    new("rows", "int", false, null, null, null, null, null, "Most rows", "7", "setting"),
                ]));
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
        fields.Find("input[type=number]").GetAttribute("value").Should().Be("5");
    }

    [Fact]
    public void A_change_names_only_the_input_that_was_changed()
    {
        var fields = RenderSaved("""{"name":"Ada","rows":5}""");

        fields.Find("input[type=number]").Change("");

        fields.Instance.ChangedInputs.Should().BeEquivalentTo(new Dictionary<string, object?> { ["rows"] = null }, "clearing a value returns it to the setting, and the name is not touched");
    }

    /// <summary>Someone who may only manage schedules must still be able to rename this one, so nothing is sent until they ask.</summary>
    [Theory]
    [InlineData("""{"name":"Ada","nickname":"A"}""", "nickname")]
    [InlineData("""{"name":"Ada","rows":"many"}""", "rows")]
    public void A_saved_value_that_the_procedure_can_no_longer_use_is_named_and_removed_only_on_request(string saved, string name)
    {
        var fields = RenderSaved(saved);

        fields.Instance.ChangedInputs.Should().BeNull();
        fields.Markup.Should().Contain("can no longer use these saved values: " + name);
        fields.Find("button").Click();

        fields.Instance.ChangedInputs.Should().BeEquivalentTo(new Dictionary<string, object?> { [name] = null });
        fields.Markup.Should().Contain("are removed when you save");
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
        .Add(c => c.SavedInputs, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(inputs)));

    private static IntegrationProcedureItemDto Item(string id, string name, string target) => new(id, name, null, null, "workflow", target, true, []);
}
