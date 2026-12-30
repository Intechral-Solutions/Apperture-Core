using System.Text.Json;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Pages.Runs;
using Apperture.Management.Ui.Client.Pages.Schedules;
using Apperture.Management.Ui.Client.Services;
using Apperture.Management.Ui.Shared;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>The inputs on the schedule page and on the run page, through the pages themselves.</summary>
public sealed class ScheduleAndRunInputsPageTests : BunitContext
{
    private readonly Mock<IManagementClient> _client = new();
    private ScheduleDetailDto _schedule = Schedule("daily", """{"name":"Ada","rows":5}""");

    public ScheduleAndRunInputsPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var capabilities = new Mock<IOperatorCapabilitiesService>();
        capabilities.Setup(c => c.GetCapabilitiesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new OperatorCapabilitiesDto(true, false, false, false, false));
        Services.AddSingleton(_client.Object);
        Services.AddSingleton(capabilities.Object);
        Services.AddSingleton<IToastService>(new ToastService());
        Services.AddSingleton<ShellOrientationService>();
        Services.AddSingleton<SessionStateService>();
        Services.AddSingleton<ResourceContextViewState>();
        _client.Setup(c => c.GetScheduleAsync("s1", It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _schedule);
        _client.Setup(c => c.GetIntegrationProceduresAsync("int-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IntegrationProcedureListDto(true, [new("daily", "Daily files", null, null, "workflow", "flow", true, [])]));
        _client.Setup(c => c.GetIntegrationProcedureAsync("int-1", "daily", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IntegrationProcedureDetailDto(
                "daily", "Daily files", null, null, "workflow", "flow", true, [],
                [new("name", "string", true, null, null, null, null, null, "Name", null), new("rows", "int", false, null, null, null, null, null, "Most rows", "7", "setting")]));
    }

    /// <summary>Someone else saves other rows, and the page is refreshed, while the name is being edited.</summary>
    [Fact]
    public void Saving_one_input_does_not_send_back_another_that_someone_else_changed()
    {
        var sent = CaptureSave();
        var page = Render<ScheduleDetail>(p => p.Add(c => c.ScheduleId, "s1"));
        Click(page, "Edit");
        _schedule = Schedule("daily", """{"name":"Ada","rows":9}""");
        Click(page, "Refresh");
        page.Find("#schedule-input-name").Input("Bob");

        Click(page, "Save");

        sent.Should().ContainSingle().Which.Inputs.Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Bob" });
    }

    [Fact]
    public void A_schedule_that_was_only_renamed_sends_no_inputs()
    {
        _schedule = Schedule("daily", """{"name":"Ada","nickname":"A"}""");
        var sent = CaptureSave();
        var page = Render<ScheduleDetail>(p => p.Add(c => c.ScheduleId, "s1"));
        Click(page, "Edit");
        page.FindAll("input").First(i => i.GetAttribute("value") == "Nightly").Change("Renamed");

        Click(page, "Save");

        sent.Should().ContainSingle().Which.Should().Be(new UpdateScheduleRequest(Name: "Renamed"));
    }

    [Fact]
    public void Turning_on_an_older_schedule_keeps_what_was_typed_into_the_open_form()
    {
        _schedule = Schedule(null, "{}");
        var sent = CaptureSave();
        var page = Render<ScheduleDetail>(p => p.Add(c => c.ScheduleId, "s1"));
        Click(page, "Edit");
        page.Find("#schedule-procedure").Change("daily");
        page.Find("#schedule-input-name").Input("Bob");
        _schedule = Schedule("daily", "{}");

        Click(page, "Enable");
        Click(page, "Save");

        sent.Should().ContainSingle().Which.Inputs.Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Bob" });
    }

    [Fact]
    public void The_run_page_lists_each_value_with_where_it_came_from()
    {
        _client.Setup(c => c.GetRunAsync("r1", It.IsAny<CancellationToken>())).ReturnsAsync(new RunDetailDto(
            "r1", "i1", "flow", "completed", DateTimeOffset.UnixEpoch, null, null, null, null, null, null, [], [], [], null, null, null, null, null, null,
            Inputs: [new("name", "Name", "Ada", "entered"), new("rows", "Most rows", "7", "setting"), new("note", "Note", "", "default"), new("old", "Old", "x", null)]));

        var page = Render<RunDetail>(p => p.Add(c => c.RunId, "r1"));

        var text = string.Join(' ', page.Nodes.Select(n => n.TextContent)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string.Join(' ', text).Should()
            .Contain("Name Ada Entered when the run was started")
            .And.Contain("Most rows 7 From the integration's saved setting")
            .And.Contain("Note (empty) Default")
            .And.Contain("Old x Source not recorded");
    }

    private List<UpdateScheduleRequest> CaptureSave()
    {
        var sent = new List<UpdateScheduleRequest>();
        _client.Setup(c => c.UpdateScheduleAsync("s1", It.IsAny<UpdateScheduleRequest>(), It.IsAny<CancellationToken>()))
            .Callback((string _, UpdateScheduleRequest request, CancellationToken _) => sent.Add(request))
            .ReturnsAsync(new ScheduleDto("s1", "Nightly", "0 0 * * *", "UTC", false, 0, null, 1));
        return sent;
    }

    private static void Click(IRenderedComponent<ScheduleDetail> page, string text) =>
        page.FindAll("button").First(b => b.TextContent.Trim() == text).Click();

    private static ScheduleDetailDto Schedule(string? procedureId, string inputs) => new(
        "s1", "Nightly", "0 0 * * *", "UTC", false, 0, """{"workflowDefinitionId":"flow"}""", 1, null, null, null, null,
        IntegrationId: "int-1", ProcedureId: procedureId, Inputs: JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(inputs));
}
