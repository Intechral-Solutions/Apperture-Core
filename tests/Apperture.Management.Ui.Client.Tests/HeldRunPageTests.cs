using System.Net;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Molecules;
using Apperture.Management.Ui.Client.Pages.Runs;
using Apperture.Management.Ui.Client.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>The decision about an interrupted step, through the run page itself.</summary>
public sealed class HeldRunPageTests : BunitContext
{
    private readonly Mock<IManagementClient> _client = new();
    private readonly List<HeldStepDecisionRequest> _sent = [];
    private RunDetailDto _run = Held();

    public HeldRunPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var capabilities = new Mock<IOperatorCapabilitiesService>();
        capabilities.Setup(c => c.GetCapabilitiesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new OperatorCapabilitiesDto(true, false, false, false, false));
        Services.AddSingleton(_client.Object);
        Services.AddSingleton(capabilities.Object);
        Services.AddSingleton<IToastService>(new ToastService());
        Services.AddSingleton<ShellOrientationService>();
        Services.AddItemUnavailable();
        _client.Setup(c => c.GetResourceContextsAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var session = new SessionStateService(_client.Object);
        Services.AddSingleton(session);
        Services.AddSingleton(new ResourceContextViewState(new FakeJsRuntime(), new TestNavigationManager("https://localhost/", "https://localhost/"), _client.Object, session));
        Services.AddSingleton(Mock.Of<IOperatorDisplayTimeZone>(z => z.TimeZoneId == "UTC"));
        _client.Setup(c => c.GetRunAsync("r1", It.IsAny<CancellationToken>())).ReturnsAsync(() => ItemRead.Found(_run));
        Allow("available");
        _client.Setup(c => c.DecideHeldStepAsync("r1", It.IsAny<HeldStepDecisionRequest>(), It.IsAny<CancellationToken>()))
            .Callback((string _, HeldStepDecisionRequest request, CancellationToken _) =>
            {
                _sent.Add(request);
                _run = Held() with { Status = "requested", Hold = null };
            })
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public void The_page_says_why_the_run_waits_and_what_the_step_reported()
    {
        var page = Open();

        page.Find("[data-testid=held-run]").TextContent.Should().Contain("Step 'Send' was interrupted");
        page.Find("[data-testid=held-step-message]").TextContent.Should().Be("The bank did not answer.");
    }

    [Fact]
    public void Running_the_step_again_needs_no_reason_and_sends_the_attempt_that_was_shown()
    {
        var page = Open();

        page.Find("[data-testid=held-repeat]").Click();
        Confirm(page, "Run again");

        page.WaitForAssertion(() => _sent.Should().Equal(new HeldStepDecisionRequest("Send", 2, "repeat", null)));
        page.WaitForAssertion(() => page.FindAll("[data-testid=held-run]").Should().BeEmpty());
        page.Markup.Should().Contain("The step runs again as soon as a worker takes the run.");
    }

    [Fact]
    public void Confirming_the_step_needs_a_reason()
    {
        var page = Open();
        page.Find("[data-testid=held-done]").Click();

        Button(page, "The step is done")!.HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=held-reason]").Input("Batch 7 is at the bank.");
        Confirm(page, "The step is done");

        page.WaitForAssertion(() => _sent.Should().Equal(new HeldStepDecisionRequest("Send", 2, "done", "Batch 7 is at the bank.")));
    }

    [Fact]
    public void A_reason_for_one_choice_is_not_sent_with_the_other()
    {
        var page = Open();
        page.Find("[data-testid=held-done]").Click();
        page.Find("[data-testid=held-reason]").Input("It is done.");
        Button(page, "Cancel")!.Click();

        page.Find("[data-testid=held-repeat]").Click();
        Confirm(page, "Run again");

        page.WaitForAssertion(() => _sent.Should().ContainSingle().Which.Reason.Should().BeNull());
    }

    [Fact]
    public void A_run_that_moved_on_keeps_the_dialog_open_and_says_so()
    {
        _client.Setup(c => c.DecideHeldStepAsync("r1", It.IsAny<HeldStepDecisionRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("conflict", null, HttpStatusCode.Conflict));
        var page = Open();

        page.Find("[data-testid=held-repeat]").Click();
        Confirm(page, "Run again");

        page.WaitForAssertion(() => page.Markup.Should().Contain("The run has moved on since this page was read."));
        Button(page, "Run again").Should().NotBeNull();
    }

    [Fact]
    public void Someone_who_may_not_decide_sees_the_reason_but_no_choices()
    {
        Allow("unavailable");

        var page = Open();

        page.FindAll("[data-testid=held-repeat], [data-testid=held-done]").Should().BeEmpty();
        page.Find("[data-testid=held-run]").TextContent.Should().Contain("You do not have permission to decide about this run.");
    }

    [Fact]
    public void A_refresh_that_fails_keeps_the_open_question_and_what_was_typed()
    {
        var page = Open();
        page.Find("[data-testid=held-done]").Click();
        page.Find("[data-testid=held-reason]").Input("Batch 7 is at the bank.");
        _client.Setup(c => c.GetRunAsync("r1", It.IsAny<CancellationToken>())).ReturnsAsync(ItemRead.Failed<RunDetailDto>());

        page.FindAll("button").First(b => b.TextContent.Trim() == "Refresh").Click();

        page.WaitForAssertion(() => page.FindComponents<ItemUnavailable>().Should().ContainSingle());
        page.Find("[data-testid=held-reason]").GetAttribute("value").Should().Be("Batch 7 is at the bank.");
        page.Find("[data-testid=held-run]").TextContent.Should().NotContain("You do not have permission", "the page does not know that");
    }

    [Fact]
    public void A_run_that_may_no_longer_be_read_leaves_nothing_on_the_page()
    {
        var page = Open();
        _client.Setup(c => c.GetRunAsync("r1", It.IsAny<CancellationToken>())).ReturnsAsync(ItemRead.Forbidden<RunDetailDto>());

        page.FindAll("button").First(b => b.TextContent.Trim() == "Refresh").Click();

        page.WaitForAssertion(() => page.FindAll("[data-testid=held-run]").Should().BeEmpty());
    }

    /// <summary>The dialog gives the focus back to the button that opened it, which it finds by id.</summary>
    [Fact]
    public void The_choices_can_get_the_focus_back()
    {
        var page = Open();

        page.FindAll("[data-testid=held-repeat], [data-testid=held-done]").Select(b => b.Id).Should().Equal("held-repeat", "held-done");
    }

    private void Allow(string state) =>
        _client.Setup(c => c.GetRunActionsAsync("r1", It.IsAny<CancellationToken>()))
            .ReturnsAsync([new ControlActionAvailabilityDto("execution.held_step.decide", state, null)]);

    private IRenderedComponent<RunDetail> Open()
    {
        var page = Render<RunDetail>(p => p.Add(c => c.RunId, "r1"));
        page.WaitForElement("[data-testid=held-run]");
        return page;
    }

    private static void Confirm(IRenderedComponent<RunDetail> page, string text)
    {
        page.WaitForState(() => Button(page, text) is { } b && !b.HasAttribute("disabled"));
        Button(page, text)!.Click();
    }

    private static AngleSharp.Dom.IElement? Button(IRenderedComponent<RunDetail> page, string text) =>
        page.FindAll("[role=dialog] button").FirstOrDefault(b => b.TextContent.Trim() == text);

    private static RunDetailDto Held() => new(
        "r1", "i1", "flow", "held", DateTimeOffset.UnixEpoch, null, null, null, null, null, null, [], [], [], null, null, null, null, null, null,
        Hold: new("Send", 2, "outcome_unknown", "Step 'Send' was interrupted.", "The bank did not answer."));
}
