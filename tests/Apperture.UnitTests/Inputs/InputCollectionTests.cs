using System.Net.Mail;
using System.Text.Json;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>Inputs that hold several values, and the types that came with them: what a class declares, what is accepted, and what a step gets.</summary>
public sealed class InputCollectionTests
{
    private const string Sent = """
        {
          "contact": " ada@example.com ", "budget": 12.50, "numbers": ["7", 8], "dates": ["2026-01-31"],
          "regions": ["West", "north", "NORTH"], "weekdays": ["friday", "Monday"],
          "lines": [{ "account": "A-1", "amount": "10.25", "urgent": true }, {}, { "account": "B-2", "amount": 3, "copies": 4 }]
        }
        """;

    [Fact]
    public void A_class_describes_lists_choices_rows_money_and_addresses()
    {
        var spec = InputSpecification.For<Several>();

        spec.Faults.Should().BeEmpty();
        spec.Fields.Select(f => (f.Name, f.Type, f.ItemType)).Should().Equal(
            ("contact", InputType.EmailAddress, null), ("budget", InputType.Money, null),
            ("numbers", InputType.List, InputType.WholeNumber), ("dates", InputType.List, InputType.Date),
            ("regions", InputType.SeveralChoices, null), ("weekdays", InputType.SeveralChoices, null), ("lines", InputType.Rows, null));
        spec.Find("budget").Should().Match<InputField>(f => f.Currency == "USD" && f.Decimals == 2 && f.Min!.Equals(0.01m));
        spec.Find("numbers").Should().Match<InputField>(f => f.Min!.Equals(1L) && f.Max!.Equals(100L) && f.MaxItems == 3 && f.MinItems == null);
        spec.Find("weekdays")!.Choices.Select(c => c.Value).Should().Equal("Monday", "Friday");
        spec.Find("lines").Should().Match<InputField>(f => f.MinItems == 2 && f.MaxItems == 50);
        spec.Find("lines")!.Columns.Select(c => (c.Name, c.Type, c.Required)).Should().Equal(
            ("account", InputType.Text, true), ("amount", InputType.Money, true), ("urgent", InputType.YesNo, false), ("copies", InputType.WholeNumber, false));
    }

    /// <summary>The way of a launch: checked, saved as JSON, read by the worker with the description, and read by the step as its class.</summary>
    [Fact]
    public void Every_value_reaches_the_step_as_the_class_declares_it()
    {
        var spec = InputSpecification.For<Several>();
        var accepted = Check(spec, Sent);
        accepted.Message.Should().BeEmpty();

        var saved = JsonSerializer.Serialize(accepted.Values);
        var worker = InputReading.ReadAcceptedRequest(saved, InputSpecification.FromJson(spec.ToJson()))!;
        var step = worker.ReadInputs<Several>();

        worker.Should().BeEquivalentTo(accepted.Values);
        step.Contact.Should().Be(new MailAddress("ada@example.com"));
        step.Budget.Should().Be(12.50m);
        step.Numbers.Should().Equal(7, 8);
        step.Dates.Should().Equal(new DateOnly(2026, 1, 31));
        step.Regions.Should().Equal(["north", "west"], "the order of the class, each once");
        step.Weekdays.Should().Equal(Weekday.Monday, Weekday.Friday);
        step.Lines.Should().BeEquivalentTo(
            [new Line { Account = "A-1", Amount = 10.25m, Urgent = true }, new Line { Account = "B-2", Amount = 3m, Copies = 4 }],
            o => o.WithStrictOrdering());
        step.Lines![0].Copies.Should().Be(1, "a cell left empty takes the default of its column");
    }

    [Fact]
    public void Text_that_holds_json_is_read_like_the_json_itself()
    {
        var given = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Sent)!;
        var asText = given.ToDictionary(v => v.Key, v => v.Value.ValueKind == JsonValueKind.Array ? v.Value.GetRawText() : (object?)v.Value);

        var result = InputSpecification.For<Several>().Check(asText, InputCheckOptions.Launch);

        result.Message.Should().BeEmpty();
        result.Values.Should().BeEquivalentTo(Check(InputSpecification.For<Several>(), Sent).Values);
    }

    [Theory]
    [InlineData("contact", "\"Ada <ada@example.com>\"", "must be one address")]
    [InlineData("contact", "\"a@example.com, b@example.com\"", "must be one address")]
    [InlineData("contact", "\"ada\"", "must be one address")]
    [InlineData("contact", "5", "must be one address")]
    [InlineData("budget", "1.005", "must have 2 decimals or fewer.")]
    [InlineData("budget", "0", "must be 0.01 or more.")]
    [InlineData("budget", "\"$5\"", "must be a number.")]
    [InlineData("numbers", "5", "must be a list of values.")]
    [InlineData("numbers", "\"5\"", "must be a list of values.")]
    [InlineData("numbers", "\"one, two\"", "must be a list of values.")]
    [InlineData("numbers", "{\"a\":1}", "must be a list of values.")]
    [InlineData("numbers", "[1,2,3,4]", "must have 3 values or fewer.")]
    [InlineData("numbers", "[1,\"two\",300]", "Item 2 must be a whole number. Item 3 must be 100 or less.")]
    [InlineData("numbers", "[[1]]", "Item 1 must be a whole number.")]
    [InlineData("numbers", "[0,0,0,0,0,0,0]", "Item 5 must be 1 or more. There are 2 more.")]
    [InlineData("regions", "[\"east\"]", "must be one of: north, south, west.")]
    [InlineData("lines", "[1,2]", "Row 1 must be a set of named values.")]
    [InlineData("lines", "{}", "must be a list of rows.")]
    [InlineData("lines", "[{\"account\":\"A\",\"amount\":1}]", "must have 2 rows or more.")]
    [InlineData("lines", "[{\"account\":\"A\",\"amount\":1},{\"account\":\"B\"}]", "Row 2: amount is required.")]
    [InlineData("lines", "[{\"account\":\"A\",\"amount\":1.001}]", "Row 1: amount must have 2 decimals or fewer.")]
    [InlineData("lines", "[{\"account\":\"A\",\"amount\":1,\"colour\":\"red\"}]", "Row 1: 'colour' is not an input that is accepted here.")]
    public void A_value_that_breaks_a_rule_is_refused_and_says_where(string name, string json, string reason)
    {
        var result = Check(InputSpecification.For<Several>(), $$"""{"{{name}}":{{json}}}""");

        result.Problems.Should().ContainSingle().Which.Should().Match<InputProblem>(p => p.Field == name && p.Message.Contains(reason));
        result.Values.Should().BeEmpty();
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("[]")]
    [InlineData("\"[]\"")]
    [InlineData("[null, \"\", \"  \"]")]
    public void A_list_without_a_value_counts_as_not_given(string json)
    {
        var result = Check(InputSpecification.For<Several>(), $$"""{"numbers":{{json}},"lines":[{},{"account":"","amount":null}]}""");

        result.Message.Should().BeEmpty();
        result.Values.Should().BeEmpty();
    }

    /// <summary>A form sends a cell that was cleared as an empty text.</summary>
    [Fact]
    public void A_cleared_cell_is_the_same_as_one_that_was_never_filled_in()
    {
        var spec = InputSpecification.For<Several>();
        var never = Check(spec, """{"lines":[{"account":"A","amount":1},{"account":"B","amount":1}]}""").Values;

        var cleared = Check(spec, """{"lines":[{"account":"A","amount":1,"urgent":"","copies":""},{"account":"B","amount":1,"copies":null}]}""");

        cleared.Message.Should().BeEmpty();
        cleared.Values.Should().BeEquivalentTo(never);
        cleared.Values["lines"].Should().BeOfType<InputList>().Which[0].Should().BeOfType<InputRow>().Which["copies"].Should().Be(1L);
        Check(spec, """{"lines":[{"account":"","amount":1}]}""").Message.Should().Contain("Row 1: account is required.");
    }

    [Fact]
    public void A_cleared_text_takes_the_default_of_its_column() =>
        Check(InputSpecification.For<WithDefaults>(), """{"none":["x"],"lines":[{"account":"A","kind":""}]}""").Values["lines"]
            .Should().BeOfType<InputList>().Which[0].Should().BeOfType<InputRow>().Which["kind"].Should().Be("normal");

    /// <summary>A faulty class is listed with its faults. It never stops the reading.</summary>
    [Fact]
    public void A_default_row_of_a_faulty_class_does_not_hide_what_is_wrong()
    {
        InputSpecification.For<TwiceNamed>().Faults.Should().Contain(f => f.Message.Contains("has a faulty column. Input 'x' is declared more than once"));
        InputSpecification.For<Unreadable>().Faults.Should().Contain(f => f.Message.Contains("reading its starting value failed: not ready"));
    }

    [Fact]
    public void A_required_list_must_hold_something()
    {
        var spec = InputSpecification.For<Mandatory>();

        Check(spec, """{"names":["  "]}""").Problems.Should().ContainSingle().Which.Message.Should().Be("names is required.");
        Check(spec, """{"names":["Ada"]}""").IsValid.Should().BeTrue();
    }

    [Fact]
    public void A_list_has_an_upper_limit_even_when_the_class_sets_none()
    {
        var spec = InputSpecification.For<Mandatory>();
        InputCheckResult With(int count) => spec.Check(new Dictionary<string, object?> { ["names"] = Enumerable.Repeat("x", count).ToList() }, InputCheckOptions.Launch);

        With(1000).IsValid.Should().BeTrue();
        With(1001).Message.Should().Contain("must have 1000 values or fewer.");
    }

    [Fact]
    public void A_value_of_a_list_is_one_line() =>
        Check(InputSpecification.For<Mandatory>(), """{"names":["one\ntwo"]}""").Message.Should().Contain("Item 1 must be on one line.");

    [Fact]
    public void Starting_values_of_the_class_are_the_default()
    {
        var spec = InputSpecification.For<WithDefaults>();

        spec.Faults.Should().BeEmpty();
        spec.Find("names")!.Default.Should().Be(new InputList(["a", "b"]));
        spec.Find("levels")!.Default.Should().Be(new InputList(["Friday"]));
        spec.Find("lines")!.Default.Should().BeOfType<InputList>().Which.Should().ContainSingle().Which.Should().BeOfType<InputRow>().Which["account"].Should().Be("A-1");
        spec.Find("none").Should().Match<InputField>(f => f.Default == null && f.Required, "an empty list is not a value the author chose");
        spec.Find("lines")!.Default.Should().BeOfType<InputList>().Which[0].Should().BeOfType<InputRow>().Which["kind"].Should().Be("normal", "an empty cell takes the default of its column");
        InputSpecification.FromJson(spec.ToJson()).Should().Be(spec);

        var values = Check(spec, """{"none":["x"]}""").Values;
        values.ReadInputs<WithDefaults>().Lines.Should().ContainSingle().Which.Amount.Should().Be(5m);
    }

    /// <summary>A step may be older than the saved request, so what no longer fits is named and never cut.</summary>
    [Fact]
    public void A_step_that_cannot_hold_a_value_names_it()
    {
        var values = new Dictionary<string, object?>
        {
            ["numbers"] = new InputList([1L, long.MaxValue]),
            ["lines"] = new InputList([new InputRow(new Dictionary<string, object?> { ["account"] = "A", ["amount"] = 1m, ["copies"] = long.MaxValue })]),
        };

        var read = () => values.ReadInputs<Several>();

        read.Should().Throw<InputReadException>().Which.Problems.Select(p => p.Message).Should().Equal(
            "numbers value 2 is larger or smaller than this step can hold.", "lines row 1: copies is larger or smaller than this step can hold.");
    }

    [Fact]
    public void Lists_and_rows_with_the_same_values_are_equal()
    {
        InputRow Row(string account) => new(new Dictionary<string, object?> { ["account"] = account, ["copies"] = null });

        new InputList([Row("A"), 1L]).Equals(new InputList([Row("A"), 1L])).Should().BeTrue();
        new InputList([Row("A")]).Equals(new InputList([Row("B")])).Should().BeFalse();
        new InputList([1L, 2L]).Equals(new InputList([2L, 1L])).Should().BeFalse();
        Row("A").Count.Should().Be(1, "a cell without a value is left out");
    }

    [Fact]
    public void A_saved_value_can_be_shown_in_words()
    {
        var spec = InputSpecification.For<Several>();
        var values = Check(spec, Sent).Values;

        spec.Find("numbers")!.Describe(values["numbers"]).Should().Be("7, 8");
        spec.Find("lines")!.Describe(JsonSerializer.SerializeToElement(values["lines"])).Should()
            .Be("Account: A-1, Amount: 10.25, Urgent: true, Copies: 1; Account: B-2, Amount: 3, Urgent: false, Copies: 4");
        spec.Find("numbers")!.Describe("not a list").Should().Be("not a list");
    }

    private static InputCheckResult Check(InputSpecification spec, string json) =>
        spec.Check(JsonSerializer.Deserialize<Dictionary<string, object?>>(json), InputCheckOptions.Launch);

    private enum Weekday
    {
        Monday,
        Friday,
    }

    [InputSpec("test.several")]
    private sealed class Several
    {
        public MailAddress? Contact { get; init; }

        [InputMoney("USD")]
        [InputRange(Min = "0.01")]
        public decimal? Budget { get; init; }

        [InputItems(3)]
        [InputRange(1, 100)]
        public IReadOnlyList<int>? Numbers { get; init; }

        public List<DateOnly>? Dates { get; init; }

        [InputChoices("north", "south", "west")]
        public string[]? Regions { get; init; }

        public IEnumerable<Weekday>? Weekdays { get; init; }

        [InputItems(50, Min = 2)]
        public IReadOnlyList<Line>? Lines { get; init; }
    }

    private sealed class Line
    {
        public required string Account { get; init; }

        [InputMoney("USD")]
        public required decimal Amount { get; init; }

        public bool Urgent { get; init; }

        public int Copies { get; init; } = 1;
    }

    private sealed class Mandatory
    {
        public required IReadOnlyList<string> Names { get; init; }
    }

    private sealed class WithDefaults
    {
        public IReadOnlyList<string> Names { get; init; } = ["a", "b"];

        public Weekday[] Levels { get; init; } = [Weekday.Friday];

        public IReadOnlyList<DefaultLine> Lines { get; init; } = [new DefaultLine { Account = "A-1", Amount = 5m, Kind = null }];

        public IReadOnlyList<string> None { get; init; } = [];
    }

    private sealed class TwiceNamed
    {
        public IReadOnlyList<TwiceNamedLine> Lines { get; init; } = [new TwiceNamedLine()];
    }

    private sealed class TwiceNamedLine
    {
        [Input(Name = "x")]
        public string? One { get; init; }

        [Input(Name = "x")]
        public string? Two { get; init; }
    }

    private sealed class Unreadable
    {
        public IReadOnlyList<UnreadableLine> Lines { get; init; } = [new UnreadableLine { IsReady = false }];
    }

    private sealed class UnreadableLine
    {
        private readonly string? _name;

        public bool IsReady { get; init; } = true;

        public string? Name { get => IsReady ? _name : throw new InvalidOperationException("not ready"); init => _name = value; }
    }

    private sealed class DefaultLine
    {
        public string? Account { get; init; }

        public decimal? Amount { get; init; }

        public string? Kind { get; init; } = "normal";
    }
}
