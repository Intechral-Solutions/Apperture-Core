using System.Text.Json;
using Apperture.Management.Ui.Forms;
using Apperture.Shared.Kernel.Inputs;
using Bunit;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>Inputs that hold several values on the form, and the parts a form is divided into.</summary>
public sealed class InputFormListTests : BunitContext
{
    private static readonly InputField Lines = new()
    {
        Name = "lines", Type = InputType.Rows, Label = "Lines", Required = true, MaxItems = 3,
        Columns =
        [
            new() { Name = "account", Type = InputType.Text, Label = "Account", Required = true, MaxLength = 5 },
            new() { Name = "amount", Type = InputType.Money, Label = "Amount", Currency = "USD", Decimals = 2 },
        ],
    };

    public InputFormListTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    [Fact]
    public void A_list_is_typed_one_value_on_each_line_and_keeps_what_is_not_right_yet()
    {
        var model = Model(new InputField { Name = "rows", Type = InputType.List, ItemType = InputType.WholeNumber, Max = 9L, MaxItems = 4 });
        var form = Show(model);
        form.Find("#run-input-rows-limits").TextContent.Should().Be("Write one value on each line. 9 or less. Up to 4 values.");

        form.Find("textarea").Input("7\n\nten\n");
        form.Find("textarea").GetAttribute("value").Should().Be("7\n\nten\n");
        form.Find(".text-error").TextContent.Should().Contain("Item 3 must be a whole number.");

        form.Find("textarea").Input("7\r\n\r\n8");
        form.FindAll(".text-error").Should().BeEmpty();
        Sent(model).Should().Be("""{"rows":[7,8]}""");
    }

    [Fact]
    public void Several_choices_are_sent_in_the_order_of_the_list_and_taking_one_back_is_no_change()
    {
        var model = new InputFormModel(
            new InputSpecification("test", 1, [new InputField { Name = "regions", Type = InputType.SeveralChoices, Choices = [new("n", "North"), new("s", "South"), new("w")] }]),
            saved: new Dictionary<string, JsonElement> { ["regions"] = JsonSerializer.SerializeToElement(new[] { "s" }) });
        var form = Show(model);
        form.FindAll("label").Select(l => l.TextContent.Trim()).Should().Equal("North", "South", "w");
        form.FindAll("input").Select(i => i.HasAttribute("checked")).Should().Equal(false, true, false);

        form.FindAll("input")[2].Change(true);
        form.FindAll("input")[0].Change(true);
        Sent(model).Should().Be("""{"regions":["n","s","w"]}""");

        form.FindAll("input")[0].Change(false);
        form.FindAll("input")[2].Change(false);
        model.HasChanges.Should().BeFalse();

        form.FindAll("input")[1].Change(false);
        model.EnteredValues().Should().BeEmpty();
        model.ChangedValues().Should().ContainKey("regions").WhoseValue.Should().BeNull();
    }

    [Fact]
    public void A_saved_choice_that_is_gone_is_named_and_can_be_taken_away()
    {
        var model = new InputFormModel(
            new InputSpecification("test", 1, [new InputField { Name = "regions", Type = InputType.SeveralChoices, Choices = [new("n", "North")] }]),
            saved: new Dictionary<string, JsonElement> { ["regions"] = JsonSerializer.SerializeToElement(new[] { "n", "x", "X" }) });
        var form = Show(model);
        form.FindAll("label").Select(l => l.TextContent.Trim()).Should().Equal("North", "x (no longer available)");

        form.FindAll("input")[1].Change(false);

        Sent(model).Should().Be("""{"regions":["n"]}""");
    }

    [Fact]
    public void Rows_are_added_filled_in_and_removed()
    {
        var model = Model(Lines);
        var form = Show(model);
        form.FindAll("table").Should().BeEmpty();
        model.Missing.Should().Equal("Lines");

        Add(form);
        form.Find("th").TextContent.Trim().Should().StartWith("Account *").And.EndWith("Up to 5 characters.");
        Focused().Should().Be(1, "the cursor goes to the new row");
        model.Missing.Should().Equal(["Lines"], "an empty row is no row");
        Cell(form, "Account, row 1").Input("A-1");
        Cell(form, "Amount, row 1").Input("10.50");
        Add(form);
        Cell(form, "Account, row 2").Input("B-2");
        Sent(model).Should().Be("""{"lines":[{"account":"A-1","amount":10.50},{"account":"B-2"}]}""");

        var second = Cell(form, "Account, row 2").Id;
        form.Find("button[aria-label='Remove row 1']").Click();

        Cell(form, "Account, row 1").GetAttribute("value").Should().Be("B-2");
        Cell(form, "Account, row 1").Id.Should().Be(second, "the row that stays is not drawn as another one");
        Sent(model).Should().Be("""{"lines":[{"account":"B-2"}]}""");

        form.Find("button[aria-label='Remove row 1']").Click();
        model.EnteredValues().Should().BeEmpty();
        form.FindAll("table").Should().BeEmpty();
    }

    /// <summary>Its value would be refused, and no cell shows it.</summary>
    [Fact]
    public void A_saved_column_that_is_gone_is_named_and_can_be_taken_away()
    {
        var model = new InputFormModel(
            new InputSpecification("test", 1, [Lines]),
            saved: new Dictionary<string, JsonElement> { ["lines"] = JsonSerializer.SerializeToElement(new[] { new { account = "A-1", colour = "red" } }) });
        var form = Show(model);
        form.Markup.Should().Contain("Saved for columns that no longer exist: colour.");

        form.FindAll("button").Single(b => b.TextContent == "Remove them").Click();

        form.Markup.Should().NotContain("no longer exist");
        Sent(model).Should().Be("""{"lines":[{"account":"A-1"}]}""");
        model.TrySend().Should().BeTrue();
    }

    /// <summary>A button that was chosen reports nothing when it is chosen again.</summary>
    [Fact]
    public void An_answer_in_a_row_can_be_taken_back_unless_it_is_required()
    {
        InputField YesNo(string name, bool required) => new() { Name = name, Type = InputType.YesNo, Label = name, Required = required };
        var model = Model(new InputField { Name = "lines", Type = InputType.Rows, Columns = [YesNo("urgent", false), YesNo("paid", true)] });
        model.Enter("lines", """[{"urgent":"true","paid":"false"}]""");
        var form = Show(model);

        form.FindAll("button").Where(b => b.TextContent == "Clear").Should().ContainSingle()
            .Which.GetAttribute("aria-label").Should().Be("Clear: urgent, row 1");
        form.Find("button[aria-label='Clear: urgent, row 1']").Click();

        Sent(model).Should().Be("""{"lines":[{"paid":false}]}""");
        form.FindAll("button").Where(b => b.TextContent == "Clear").Should().BeEmpty();
        Focused().Should().Be(1, "the button is gone, so the cursor goes to the cell");
    }

    /// <summary>Drawing every cell after each key made typing slow in a table with a hundred rows.</summary>
    [Fact]
    public void Typing_in_one_cell_does_not_draw_the_others_again()
    {
        var form = Show(Model(Lines));
        Add(form);
        Add(form);
        Cell(form, "Account, row 1").Input("A");
        var cells = form.FindComponents<InputControl>().Where(c => c.Instance.AriaLabel is not null).ToList();
        cells.Should().HaveCount(4);
        var before = cells.Select(c => c.RenderCount).ToList();

        Cell(form, "Account, row 1").Input("AB");

        cells.Select((c, i) => c.RenderCount > before[i]).Should().Equal(true, false, false, false);
    }

    [Fact]
    public void Time_zones_are_listed_once_for_the_whole_table()
    {
        var model = Model(new InputField { Name = "lines", Type = InputType.Rows, Columns = [new() { Name = "zone", Type = InputType.TimeZone, Label = "Zone" }] });
        var form = Show(model);
        Add(form);
        Add(form);

        var list = form.FindAll("datalist").Should().ContainSingle().Which.Id;
        form.FindAll("input").Select(i => i.GetAttribute("list")).Should().Equal(list, list);
    }

    [Fact]
    public void No_more_rows_can_be_added_than_the_module_allows()
    {
        var form = Show(Model(Lines));

        for (var i = 0; i < 3; i++)
            Add(form);

        AddButton(form).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void Only_the_cell_with_a_problem_is_marked_and_the_message_names_its_row()
    {
        var model = Model(Lines);
        var form = Show(model);
        Add(form);
        Cell(form, "Account, row 1").Input("A-1");
        Add(form);
        Cell(form, "Amount, row 2").Input("1.234");

        form.FindAll("[aria-invalid=true]").Select(e => e.GetAttribute("aria-label")).Should().Equal("Account, row 2", "Amount, row 2");
        form.Find("#run-input-lines-problem").TextContent.Should().Contain("Row 2: account is required.").And.Contain("Row 2: amount must have 2 decimals or fewer.");
        Cell(form, "Amount, row 2").GetAttribute("aria-describedby").Should().Contain("run-input-lines-problem");

        var before = Focused();
        form.InvokeAsync(() => form.Instance.TrySendAsync());
        Focused().Should().Be(before + 1, "the cursor goes to the first cell with a problem");
    }

    [Fact]
    public void An_amount_names_its_currency_and_a_list_from_a_setting_reads_as_words()
    {
        var form = Show(Model(new InputField { Name = "budget", Type = InputType.Money, Currency = "USD", Decimals = 2, Min = 1m }));
        form.Find("#run-input-budget-currency").TextContent.Should().Be("USD");
        form.Find("input").GetAttribute("aria-describedby").Should().StartWith("run-input-budget-currency");
        form.Find("#run-input-budget-limits").TextContent.Should().Be("1 USD or more.");

        var spec = new InputSpecification("test", 1, [Lines with { Required = false }]);
        var model = new InputFormModel(spec, new Dictionary<string, InputStartingValue>
        {
            ["lines"] = new(JsonSerializer.SerializeToElement(new[] { new { account = "A-1", amount = 2.5m } }), InputSources.Setting),
        });
        var list = Show(model);
        Cell(list, "Amount, row 1").GetAttribute("value").Should().Be("2.5");
        Cell(list, "Amount, row 1").Input("3");
        list.Find("#run-input-lines-note").TextContent.Should().Be("Used for this run instead of the integration's saved setting, Account: A-1, Amount: 2.5 USD.");
    }

    [Fact]
    public void A_damaged_list_is_shown_as_it_was_saved()
    {
        var model = new InputFormModel(
            new InputSpecification("test", 1, [Lines with { Required = false }]),
            saved: new Dictionary<string, JsonElement> { ["lines"] = JsonSerializer.SerializeToElement("A-1;B-2") });

        var form = Show(model);

        form.Markup.Should().Contain("A-1;B-2").And.Contain("This cannot be used.");
        form.FindAll("button").Single(b => b.TextContent == "Clear").Click();
        model.ChangedValues().Should().ContainKey("lines").WhoseValue.Should().BeNull();
    }

    [Fact]
    public void Groups_divide_the_form_and_what_is_in_none_comes_last()
    {
        InputField Text(string name) => new() { Name = name, Type = InputType.Text, Label = name };
        var spec = new InputSpecification("test", 1, [Text("loose"), Text("one"), Text("two")], [new InputGroup("First", ["two"], "Why."), new InputGroup("Then", ["one"])]);

        var form = Show(new InputFormModel(spec));

        form.FindAll("fieldset > legend").Select(l => l.TextContent).Should().Equal("First", "Then", "Other");
        form.FindAll("fieldset").Select(f => f.QuerySelector("input")!.Id).Should().Equal("run-input-two", "run-input-one", "run-input-loose");
        form.Find("fieldset p").TextContent.Should().Be("Why.");
        Show(new InputFormModel(new InputSpecification("test", 1, [Text("loose")]))).FindAll("fieldset").Should().BeEmpty();
    }

    private IRenderedComponent<InputForm> Show(InputFormModel model) => Render<InputForm>(p => p.Add(f => f.Model, model));

    private static InputFormModel Model(InputField field) => new(new InputSpecification("test", 1, [field]));

    private static string Sent(InputFormModel model) => JsonSerializer.Serialize(model.EnteredValues());

    private static AngleSharp.Dom.IElement AddButton(IRenderedComponent<InputForm> form) => form.FindAll("button").Single(b => b.TextContent == "Add a row");

    private static void Add(IRenderedComponent<InputForm> form) => AddButton(form).Click();

    private static AngleSharp.Dom.IElement Cell(IRenderedComponent<InputForm> form, string name) => form.Find($"input[aria-label='{name}']");

    private int Focused() => JSInterop.Invocations.Count(i => i.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase));
}
