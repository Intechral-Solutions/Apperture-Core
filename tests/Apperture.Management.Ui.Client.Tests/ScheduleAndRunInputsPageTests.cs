using System.Text.Json;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Pages.Runs;
using Apperture.Management.Ui.Client.Pages.Schedules;
using Apperture.Management.Ui.Client.Services;
using Apperture.Management.Ui.Shared;
using Apperture.Shared.Kernel.Inputs;
using Bunit;
using Microsoft.AspNetCore.Components.Routing;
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
        _client.Setup(c => c.GetResourceContextsAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var session = new SessionStateService(_client.Object);
        Services.AddSingleton(session);
        Services.AddSingleton(new ResourceContextViewState(new FakeJsRuntime(), new TestNavigationManager("https://localhost/", "https://localhost/"), _client.Object, session));
        Services.AddSingleton(Mock.Of<IOperatorDisplayTimeZone>(z => z.TimeZoneId == "UTC"));
        _client.Setup(c => c.GetScheduleAsync("s1", It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => ItemRead.Found(_schedule));
        _client.Setup(c => c.GetIntegrationProceduresAsync("int-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IntegrationProcedureListDto(true, [new("daily", "Daily files", null, null, "workflow", "flow", true, [])]));
        _client.Setup(c => c.GetIntegrationProcedureAsync("int-1", "daily", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IntegrationProcedureDetailDto(
                "daily", "Daily files", null, null, "workflow", "flow", true, [],
                new InputSpecification("test", 1,
                [
                    new InputField { Name = "name", Type = InputType.Text, Label = "Name", Required = true },
                    new InputField { Name = "rows", Type = InputType.WholeNumber, Label = "Most rows" },
                ]),
                new Dictionary<string, InputStartingValueDto> { ["rows"] = new(JsonSerializer.SerializeToElement(7), "setting") }));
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
        page.WaitForAssertion(() => _client.Verify(c => c.GetScheduleAsync("s1", It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2)));
        page.WaitForElement("#schedule-input-name").Input("Bob");

        Click(page, "Save");

        page.WaitForAssertion(() => sent.Should().ContainSingle());
        sent.Should().ContainSingle().Which.Inputs.Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Bob" });
    }

    /// <summary>Closing the tab is answered by the browser from what the page said last, so typing must reach the page.</summary>
    [Fact]
    public void Typing_an_input_makes_the_browser_ask_before_the_tab_is_closed()
    {
        var page = Render<ScheduleDetail>(p => p.Add(c => c.ScheduleId, "s1"));
        Click(page, "Edit");
        var name = page.WaitForElement("#schedule-input-name");
        page.FindComponent<NavigationLock>().Instance.ConfirmExternalNavigation.Should().BeFalse();

        name.Input("Bob");

        page.WaitForAssertion(() => page.FindComponent<NavigationLock>().Instance.ConfirmExternalNavigation.Should().BeTrue());
    }

    [Fact]
    public void A_schedule_that_was_only_renamed_sends_no_inputs()
    {
        _schedule = Schedule("daily", """{"name":"Ada","nickname":"A"}""");
        var sent = CaptureSave();
        var page = Render<ScheduleDetail>(p => p.Add(c => c.ScheduleId, "s1"));
        Click(page, "Edit");
        page.WaitForElement("#schedule-input-name");
        page.Find("input[value=Nightly]").Change("Renamed");

        Click(page, "Save");

        page.WaitForAssertion(() => sent.Should().ContainSingle());
        sent.Should().ContainSingle().Which.Should().Be(new UpdateScheduleRequest(Name: "Renamed"));
    }

    [Fact]
    public void Turning_on_an_older_schedule_keeps_what_was_typed_into_the_open_form()
    {
        _schedule = Schedule(null, "{}");
        var sent = CaptureSave();
        var page = Render<ScheduleDetail>(p => p.Add(c => c.ScheduleId, "s1"));
        Click(page, "Edit");
        page.WaitForElement("#schedule-procedure").Change("daily");
        page.WaitForElement("#schedule-input-name").Input("Bob");
        _schedule = Schedule("daily", "{}");

        _client.Setup(c => c.EnableScheduleAsync("s1", It.IsAny<CancellationToken>())).Callback(() => _schedule = _schedule with { Enabled = true }).Returns(Task.CompletedTask);
        Click(page, "Enable");
        page.WaitForAssertion(() => _client.Verify(c => c.GetScheduleAsync("s1", It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2)));
        Click(page, "Save");

        page.WaitForAssertion(() => sent.Should().ContainSingle());
        sent.Should().ContainSingle().Which.Inputs.Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Bob" });
        sent[0].Enabled.Should().BeNull("saving must not turn the schedule off again");
    }

    [Fact]
    public void The_run_page_lists_each_value_with_where_it_came_from()
    {
        _client.Setup(c => c.GetRunActionsAsync("r1", It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _client.Setup(c => c.GetRunAsync("r1", It.IsAny<CancellationToken>())).ReturnsAsync(ItemRead.Found(new RunDetailDto(
            "r1", "i1", "flow", "completed", DateTimeOffset.UnixEpoch, null, null, null, null, null, null, [], [], [], null, null, null, null, null, null,
            Inputs: [new("name", "Name", "Ada", "entered"), new("rows", "Most rows", "7", "setting"), new("note", "Note", "", "default"), new("old", "Old", "x", null)])));

        var page = Render<RunDetail>(p => p.Add(c => c.RunId, "r1"));

        page.WaitForAssertion(() =>
        {
            var text = string.Concat(string.Concat(page.Nodes.Select(n => n.TextContent)).Where(c => !char.IsWhiteSpace(c)));
            text.Should().Contain("NameAdaEnteredwhentherunwasstarted")
                .And.Contain("Mostrows7Fromtheintegration'ssavedsetting")
                .And.Contain("Note(empty)Default")
                .And.Contain("OldxSourcenotrecorded");
        });
    }

    [Fact]
    public void A_refresh_that_fails_keeps_what_was_typed_into_the_open_form()
    {
        Services.AddItemUnavailable();
        var sent = CaptureSave();
        var page = Render<ScheduleDetail>(p => p.Add(c => c.ScheduleId, "s1"));
        Click(page, "Edit");
        page.WaitForElement("#schedule-input-name").Input("Bob");
        _client.Setup(c => c.GetScheduleAsync("s1", It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(ItemRead.Failed<ScheduleDetailDto>());

        Click(page, "Refresh");
        page.WaitForAssertion(() => page.Markup.Should().Contain("This schedule could not be loaded."));
        Click(page, "Save");

        page.WaitForAssertion(() => sent.Should().ContainSingle());
        sent.Should().ContainSingle().Which.Inputs.Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Bob" });
    }

    private List<UpdateScheduleRequest> CaptureSave()
    {
        var sent = new List<UpdateScheduleRequest>();
        _client.Setup(c => c.UpdateScheduleAsync("s1", It.IsAny<UpdateScheduleRequest>(), It.IsAny<CancellationToken>()))
            .Callback((string _, UpdateScheduleRequest request, CancellationToken _) => sent.Add(request))
            .ReturnsAsync(new ScheduleDto("s1", "Nightly", "0 0 * * *", "UTC", false, 0, null, 1));
        return sent;
    }

    private static void Click(IRenderedComponent<ScheduleDetail> page, string text)
    {
        page.WaitForState(() => Button() is not null);
        Button()!.Click();

        AngleSharp.Dom.IElement? Button() => page.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == text && !b.HasAttribute("disabled"));
    }

    private static ScheduleDetailDto Schedule(string? procedureId, string inputs) => new(
        "s1", "Nightly", "0 0 * * *", "UTC", false, 0, """{"workflowDefinitionId":"flow"}""", 1, null, null, null, null,
        IntegrationId: "int-1", ProcedureId: procedureId, Inputs: JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(inputs));
}
