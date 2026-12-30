using System.Net;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>The item was read, but something else on its page was not. The item stays on screen.</summary>
public sealed class ItemPagesPartialReadTests : ItemPageTestContext
{
    private const string Times = "\"createdAt\":\"2026-01-01T00:00:00Z\",\"updatedAt\":\"2026-01-01T00:00:00Z\"";
    private const string TimesUtc = "\"createdAtUtc\":\"2026-01-01T00:00:00Z\",\"updatedAtUtc\":\"2026-01-01T00:00:00Z\"";

    private const string Integration =
        "{\"id\":\"x1\",\"displayName\":\"Payroll sync\",\"moduleId\":\"m1\",\"state\":\"Active\"," + Times + "}";

    private const string Definition =
        "{\"id\":\"x1\",\"displayName\":\"Late run\",\"sourceKind\":\"custom\",\"origin\":\"operator\",\"scope\":\"platform\","
        + "\"mutability\":\"fullyEditable\",\"isEnabled\":true,\"ruleJson\":\"{}\",\"templateJson\":\"{}\"," + TimesUtc + "}";

    private const string Application =
        "{\"id\":\"x1\",\"name\":\"Payroll\",\"slug\":\"payroll\",\"kind\":\"application\",\"state\":\"active\",\"isReserved\":false,"
        + TimesUtc + "}";

    private const string Run =
        "{\"runId\":\"x1\",\"executionInstanceId\":\"e1\",\"executionDefinitionId\":\"d1\",\"status\":\"Failed\","
        + "\"createdAt\":\"2026-01-01T00:00:00Z\",\"lifecycleEvents\":[],\"stepInstances\":[],\"controlRequests\":[]}";

    [Theory]
    [InlineData("IntegrationNotifications", "/integrations/x1/notifications", "integrations/x1", Integration, "Some of this page could not be loaded.")]
    [InlineData("NotificationDefinitionDetail", "/config/notifications/definitions/x1", "notification-definitions/x1", Definition, "Some of this page could not be loaded.")]
    [InlineData("ApplicationDetail", "/config/applications/x1", "resource-contexts/x1", Application, "The resource counts could not be loaded.")]
    [InlineData("IntegrationSchedules", "/integrations/x1/schedules", "integrations/x1", Integration, "The schedules could not be loaded.")]
    public void A_refused_part_leaves_the_item_on_screen(string page, string address, string itemPath, string item, string message)
    {
        // Everything but the item answers 404.
        var server = new StubHttpMessageHandler().Respond(itemPath, HttpStatusCode.OK, item);

        var cut = ItemPages.Open(this, server, page, address);

        cut.WaitForAssertion(() => cut.Markup.Should().Contain(message));
        cut.Markup.Should().NotContain("no longer available").And.NotContain("No schedules yet");
        cut.Markup.Should().NotContain("This integration could not be loaded.");
    }

    [Fact]
    public void People_who_may_not_list_users_keep_the_rest_of_the_definition_page()
    {
        var server = new StubHttpMessageHandler()
            .Respond("notification-definitions/x1", HttpStatusCode.OK, Definition)
            .Respond("notification-definitions/x1/subscriptions", HttpStatusCode.OK, "[]")
            .Respond("notification-instances", HttpStatusCode.OK, "[]")
            .Respond("users", HttpStatusCode.Forbidden)
            .Respond("operational-teams", HttpStatusCode.OK, "[]")
            .Respond("managed-contacts", HttpStatusCode.OK, "[]");

        var cut = ItemPages.Open(this, server, "NotificationDefinitionDetail", "/config/notifications/definitions/x1");

        cut.WaitForAssertion(() => cut.Markup.Should()
            .Contain("Some of the people, teams or contacts to choose from could not be loaded."));
        cut.Markup.Should().NotContain("This notification definition could not be loaded.");
        server.Count("managed-contacts").Should().Be(1, "the page reads once, and one refused list does not stop the others");
    }

    [Fact]
    public void Retry_shows_the_item_once_it_can_be_read()
    {
        const string path = "runtime-instances/x1/controls/shutdown/requests";
        var server = new StubHttpMessageHandler().Respond(path, HttpStatusCode.InternalServerError);
        var cut = ItemPages.Open(this, server, "RuntimeShutdownRequestsList", "/runtimes/x1/controls/shutdown/requests");
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("This runtime could not be loaded."));

        server.Respond(path, HttpStatusCode.OK, "[]");
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Retry").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().NotContain("could not be loaded"));
    }

    [Fact]
    public void A_new_run_stays_announced_when_the_reload_after_it_fails()
    {
        var server = new StubHttpMessageHandler()
            .Respond("runs/x1", HttpStatusCode.OK, Run)
            .Respond("runs/x1/actions", HttpStatusCode.OK, """[{"actionKind":"execution.retry","availabilityState":"available"}]""")
            .Respond("runs/x1/timeline", HttpStatusCode.OK, "null")
            .Respond(
                "runs/x1/retry",
                HttpStatusCode.OK,
                """{"originalRunId":"x1","runId":"x2","workflowInstanceId":"w","workflowDefinitionId":"d","status":"requested","retryOfRunId":"x1"}""");
        var cut = ItemPages.Open(this, server, "RunDetail", "/runs/x1");
        cut.WaitForAssertion(() => RetryRun().HasAttribute("disabled").Should().BeFalse());

        server.Respond("runs/x1", HttpStatusCode.InternalServerError);
        RetryRun().Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("This run could not be loaded."));
        cut.Markup.Should().Contain("New run created: x2");

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Retry").Click();
        cut.WaitForAssertion(() => server.Count("runs/x1").Should().BeGreaterThan(2));
        cut.Markup.Should().Contain("New run created: x2", "reading the run again does not take the news away");

        AngleSharp.Dom.IElement RetryRun() => cut.FindAll("button").Single(b => b.TextContent.Trim() == "Retry (new run)");
    }

    [Fact]
    public void A_failed_read_is_not_shown_as_an_empty_list_of_notifications()
    {
        var server = new StubHttpMessageHandler().Respond("integrations/x1", HttpStatusCode.OK, Integration);

        var cut = ItemPages.Open(this, server, "IntegrationNotifications", "/integrations/x1/notifications");

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Some of this page could not be loaded."));
        cut.Markup.Should().NotContain("No definitions apply").And.NotContain("No explicit subscriptions")
            .And.NotContain("None in window");
    }

    [Fact]
    public async Task Polling_waits_for_a_running_refresh_and_then_shows_what_changed()
    {
        var server = new StubHttpMessageHandler()
            .Respond("runs/x1", HttpStatusCode.OK, Run)
            .Respond("runs/x1/actions", HttpStatusCode.OK, "[]")
            .Respond("runs/x1/timeline", HttpStatusCode.OK, "null");
        var cut = ItemPages.Open(this, server, "RunDetail", "/runs/x1");
        cut.WaitForAssertion(() => Refresh().HasAttribute("disabled").Should().BeFalse());

        var slow = new TaskCompletionSource();
        server.RespondWhen("runs/x1", slow, HttpStatusCode.OK, Run);
        var before = server.Count("runs/x1");
        cut.Find("input[type=checkbox]").Change(true);
        Refresh().Click();
        await Task.Delay(TimeSpan.FromSeconds(3)); // longer than one poll
        server.Count("runs/x1").Should().Be(before + 1, "a poll does not overtake what the person asked for");

        slow.SetResult();
        cut.WaitForAssertion(() => Refresh().HasAttribute("disabled").Should().BeFalse());

        server.Respond("runs/x1", HttpStatusCode.NotFound);
        cut.WaitForAssertion(
            () => cut.Markup.Should().Contain("This run is no longer available."), TimeSpan.FromSeconds(6));

        AngleSharp.Dom.IElement Refresh() => cut.FindAll("button").Single(b => b.TextContent.Trim() == "Refresh");
    }

    [Fact]
    public async Task A_slow_answer_about_one_run_does_not_replace_the_next_run()
    {
        var slow = new TaskCompletionSource();
        var server = new StubHttpMessageHandler()
            .RespondWhen("runs/x1", slow, HttpStatusCode.OK, Run)
            .Respond("runs/x2", HttpStatusCode.NotFound);
        var cut = ItemPages.Open(this, server, "RunDetail", "/runs/x1");
        cut.WaitForAssertion(() => server.Count("runs/x1").Should().Be(1));

        await cut.InvokeAsync(() => cut.Instance.SetParametersAsync(
            ParameterView.FromDictionary(new Dictionary<string, object?> { ["RunId"] = "x2" })));
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("This run is no longer available."));
        slow.SetResult();
        await cut.InvokeAsync(() => Task.CompletedTask);

        cut.Markup.Should().Contain("This run is no longer available.");
        server.Count("runs/x1/actions").Should().Be(0);
    }
}
