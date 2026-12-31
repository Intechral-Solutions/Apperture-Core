using System.Text.Json;
using System.Text.RegularExpressions;
using Apperture.BrowserTests.Infrastructure;
using Apperture.ControlPlane.Security;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;

namespace Apperture.BrowserTests;

/// <summary>
/// The launch form with every type of input, by keyboard, and what happens when it is left. The procedure is made up here and
/// answered in the server's place, so the product carries no page or module that exists only for a test.
/// </summary>
[Collection(BrowserHarnessCollection.Name)]
public sealed class InputFormBrowserTests(BrowserHarness harness)
{
    private const string Address = "/execute?integrationId=int-made-up&kind=procedure&procedureId=Test.everything";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly InputSpecification Everything = new("Test.everything", 1,
    [
        new InputField { Name = "text", Type = InputType.Text, Label = "Name", Help = "Shown in the result.", Required = true },
        new InputField { Name = "longText", Type = InputType.LongText, Label = "Remarks" },
        new InputField { Name = "whole", Type = InputType.WholeNumber, Label = "Most rows", Min = 1L, Max = 500L },
        new InputField { Name = "exact", Type = InputType.Decimal, Label = "Rate" },
        new InputField { Name = "yesNo", Type = InputType.YesNo, Label = "Strict" },
        new InputField { Name = "date", Type = InputType.Date, Label = "Due" },
        new InputField { Name = "time", Type = InputType.Time, Label = "Closing time" },
        new InputField { Name = "moment", Type = InputType.DateTime, Label = "Changed since" },
        new InputField { Name = "duration", Type = InputType.Duration, Label = "Wait" },
        new InputField { Name = "choice", Type = InputType.Choice, Label = "Mode", Choices = [new("a", "First"), new("b", "Second")] },
        new InputField { Name = "address", Type = InputType.WebAddress, Label = "Address" },
        new InputField { Name = "zone", Type = InputType.TimeZone, Label = "Clock" },
        new InputField { Name = "contact", Type = InputType.EmailAddress, Label = "Contact" },
        new InputField { Name = "budget", Type = InputType.Money, Label = "Budget", Currency = "USD", Decimals = 2 },
        new InputField { Name = "regions", Type = InputType.SeveralChoices, Label = "Regions", Choices = [new("n", "North"), new("s", "South"), new("w", "West")] },
        new InputField { Name = "tags", Type = InputType.List, Label = "Tags", ItemType = InputType.Text },
        new InputField
        {
            Name = "lines", Type = InputType.Rows, Label = "Lines",
            Columns = [new() { Name = "account", Type = InputType.Text, Label = "Account", Required = true }, new() { Name = "amount", Type = InputType.Money, Label = "Amount", Currency = "USD", Decimals = 2 }],
        },
    ],
    [
        new InputGroup("One value each", ["text", "longText", "whole", "exact", "yesNo", "date", "time", "moment", "duration", "choice", "address", "zone", "contact", "budget"]),
        new InputGroup("Several values", ["regions", "tags", "lines"], "Leave these empty when there are none."),
    ]);

    /// <summary>Everything a pointer could do is done with the keyboard: move with Tab, type, choose with the arrow keys, and start with Enter.</summary>
    [BrowserFact]
    public async Task Every_control_can_be_filled_in_by_keyboard_and_only_what_was_entered_is_sent()
    {
        var (context, sent) = await OpenContextAsync();
        await using var _ = context;
        var page = await OpenFormAsync(context);

        await page.GetByLabel("Name *").FocusAsync();
        await page.Keyboard.TypeAsync("Ada");
        await NextAsync(page, "longText");
        await page.Keyboard.TypeAsync("Two");
        await page.Keyboard.PressAsync("Enter");
        await page.Keyboard.TypeAsync("lines");
        await NextAsync(page, "whole");
        await page.Keyboard.TypeAsync("9");
        await NextAsync(page, "exact");
        await page.Keyboard.TypeAsync("0.10");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Space");
        await page.Keyboard.PressAsync("ArrowRight");
        await FocusIsInAsync(page, "yesNo");
        await page.GetByLabel("Mode").FocusAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await page.Keyboard.PressAsync("ArrowDown");

        // How a date is typed depends on the language of the browser, so these are filled in as a value.
        await page.GetByLabel("Due").FillAsync("2026-01-31");
        await page.GetByLabel("Closing time").FillAsync("14:30:05");
        await page.GetByLabel("Changed since").FillAsync("2026-07-01T10:00:05");
        await page.GetByLabel("Wait").FillAsync("01:30:00");
        await page.GetByLabel("Address").FillAsync("https://example.com");
        await page.GetByLabel("Contact").FillAsync("ada@example.com");
        await page.GetByLabel("Budget").FocusAsync();
        await page.Keyboard.TypeAsync("12.50");
        await page.Keyboard.PressAsync("Tab");
        await FocusIsInAsync(page, "regions");
        await page.Keyboard.PressAsync("Space");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Space");
        await NextAsync(page, "tags");
        await page.Keyboard.TypeAsync("red");
        await page.Keyboard.PressAsync("Enter");
        await page.Keyboard.TypeAsync("blue");
        await NextAsync(page, "lines");
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForFunctionAsync("() => document.activeElement?.getAttribute('aria-label') === 'Account, row 1'");
        await page.Keyboard.TypeAsync("A-1");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.TypeAsync("3");
        await page.Locator("#run-input-choice").WaitForAsync();
        var launch = page.GetByRole(AriaRole.Button, new() { Name = "Launch", Exact = true });
        await launch.WaitForEnabledAsync();
        await launch.FocusAsync();
        await page.Keyboard.PressAsync("Enter");

        await page.WaitForTextAsync("Go to run detail");
        var body = JsonDocument.Parse(sent.Should().ContainSingle().Subject).RootElement.GetProperty("parameters");
        body.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(Everything.Fields.Select(f => f.Name).Except(["zone"]), "the time zone was left alone");
        body.GetProperty("text").GetString().Should().Be("Ada");
        body.GetProperty("longText").GetString().Should().Be("Two\nlines");
        body.GetProperty("whole").GetInt64().Should().Be(9);
        body.GetProperty("exact").GetRawText().Should().Be("0.10");
        body.GetProperty("yesNo").GetBoolean().Should().BeFalse();
        body.GetProperty("choice").GetString().Should().Be("b");
        body.GetProperty("date").GetString().Should().Be("2026-01-31");
        body.GetProperty("budget").GetRawText().Should().Be("12.50");
        body.GetProperty("regions").GetRawText().Should().Be("""["n","w"]""");
        body.GetProperty("tags").GetRawText().Should().Be("""["red","blue"]""");
        body.GetProperty("lines").GetRawText().Should().Be("""[{"account":"A-1","amount":3}]""");
        Everything.Check(body.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value), InputCheckOptions.Launch).IsValid.Should().BeTrue();

        // It was sent, so the page can be left without a question.
        await page.GetByRole(AriaRole.Link, new() { Name = "Run history" }).ClickAsync();
        await page.WaitForURLAsync(new Regex("/runs"));
    }

    [BrowserFact]
    public async Task Every_control_has_its_name_and_a_problem_is_announced_and_gets_the_cursor()
    {
        var (context, sent) = await OpenContextAsync();
        await using var _ = context;
        var page = await OpenFormAsync(context);

        foreach (var field in Everything.Fields)
        {
            var name = field.Label + (field.Required ? " *" : "");
            (await page.GetByLabel(name, new() { Exact = true }).First.IsVisibleAsync()).Should().BeTrue(name);
        }

        (await page.GetByRole(AriaRole.Group, new() { Name = "Several values" }).GetByLabel("Tags").IsVisibleAsync()).Should().BeTrue("a part of the form is named by its title");

        await page.GetByLabel("Name *").FillAsync("Ada");
        await page.GetByLabel("Most rows").FillAsync("501");
        await page.GetByRole(AriaRole.Button, new() { Name = "Launch", Exact = true }).ClickAsync();

        await FocusIsInAsync(page, "whole");
        (await page.GetByRole(AriaRole.Alert).AllTextContentsAsync()).Should().Contain(t => t.Contains("500"));
        (await page.Locator("#run-input-whole").GetAttributeAsync("aria-describedby")).Should().StartWith("run-input-whole-problem");
        sent.Should().BeEmpty();
    }

    [BrowserFact]
    public async Task Leaving_with_typed_values_asks_first_by_link_by_Back_and_by_closing_the_tab()
    {
        var (context, _) = await OpenContextAsync();
        await using var __ = context;
        var page = await context.NewPageAsync();
        await page.GotoAsync(harness.Origins.Ui + "/runs");
        await page.WaitForShellAsync();
        await page.NavigateSpaAsync(Address);
        await page.GetByLabel("Name *").FillAsync("Ada");
        var question = page.GetByText("Leave without saving?");

        await page.GetByRole(AriaRole.Link, new() { Name = "Run history" }).ClickAsync();
        await question.WaitForAsync();
        await page.GetByTestId("confirm-cancel").ClickAsync();
        await question.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        (await page.GetByLabel("Name *").InputValueAsync()).Should().Be("Ada");

        await page.EvaluateAsync("() => history.back()");
        await question.WaitForAsync();
        await page.GetByTestId("confirm-cancel").ClickAsync();
        new Uri(page.Url).AbsolutePath.Should().Be("/execute");

        var asked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Dialog += async (_, dialog) =>
        {
            asked.TrySetResult(dialog.Type);
            await dialog.DismissAsync();
        };
        await page.CloseAsync(new() { RunBeforeUnload = true });
        (await asked.Task.WaitAsync(TimeSpan.FromSeconds(30))).Should().Be("beforeunload");

        await page.EvaluateAsync("() => history.back()");
        await question.WaitForAsync();
        await page.GetByTestId("confirm-accept").ClickAsync();
        await page.WaitForURLAsync(new Regex("/runs"));
    }

    private async Task<(IBrowserContext Context, List<string> Sent)> OpenContextAsync()
    {
        await harness.ResetAsync();
        var context = await harness.NewContextAsync();
        await harness.SignInAsync(context);
        var sent = new List<string>();
        await context.RouteAsync(new Regex(@"/api/integrations(\?.*)?$|/api/integrations/int-made-up(/|\?|$)"), async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            object? answer = path switch
            {
                _ when path.EndsWith("/integrations", StringComparison.Ordinal) =>
                    new[] { new { Id = "int-made-up", DisplayName = "Import", ModuleId = "Test", State = "Active", CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch } },
                _ when path.EndsWith("/procedures", StringComparison.Ordinal) =>
                    new IntegrationProcedureListResponse(true, [new("Test.everything", "Everything", null, null, "workflow", "Test.flow", true, [])]),
                _ when path.EndsWith("/launch", StringComparison.Ordinal) =>
                    new IntegrationProcedureLaunchResponse("run-made-up", "run-made-up", null, "Test.flow", "Pending", "workflow"),
                _ when path.EndsWith("/procedures/Test.everything", StringComparison.Ordinal) =>
                    new IntegrationProcedureDetailDto("Test.everything", "Everything", null, null, "workflow", "Test.flow", true, [], Everything, new Dictionary<string, InputStartingValueDto>()),
                _ => null,
            };
            if (path.EndsWith("/launch", StringComparison.Ordinal))
                sent.Add(route.Request.PostData ?? "");
            await route.FulfillAsync(new()
            {
                Status = answer is null ? 404 : path.EndsWith("/launch", StringComparison.Ordinal) ? 202 : 200,
                ContentType = "application/json",
                Body = JsonSerializer.Serialize(answer, Web),
                Headers = new Dictionary<string, string>
                {
                    ["Access-Control-Allow-Origin"] = harness.Origins.Ui, ["Access-Control-Allow-Credentials"] = "true",
                },
            });
        });
        return (context, sent);
    }

    private async Task<IPage> OpenFormAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync(harness.Origins.Ui + Address);
        await page.GetByLabel("Name *").WaitForAsync();
        return page;
    }

    private static async Task NextAsync(IPage page, string name)
    {
        await page.Keyboard.PressAsync("Tab");
        await FocusIsInAsync(page, name);
    }

    private static async Task FocusIsInAsync(IPage page, string name) =>
        await page.WaitForFunctionAsync("id => document.activeElement?.closest('#' + id) !== null", "run-input-" + name);
}
