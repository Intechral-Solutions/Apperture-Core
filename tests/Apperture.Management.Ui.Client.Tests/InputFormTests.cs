using System.Text.Json;
using Apperture.Management.Ui.Forms;
using Apperture.Shared.Kernel.Inputs;
using Bunit;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>The one input form: what each kind of input looks like, what counts as entered, and what is said about it.</summary>
public sealed class InputFormTests : BunitContext
{
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public InputFormTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    /// <summary>A new type without a control of its own would silently become a text box, so every type is named here.</summary>
    [Theory]
    [InlineData(InputType.Text, "input[type=text]")]
    [InlineData(InputType.LongText, "textarea")]
    [InlineData(InputType.WholeNumber, "input[inputmode=text]")]
    [InlineData(InputType.Decimal, "input[inputmode=text]")]
    [InlineData(InputType.YesNo, "[role=radiogroup] input[type=radio]")]
    [InlineData(InputType.Date, "input[type=date]")]
    [InlineData(InputType.Time, "input[type=time]")]
    [InlineData(InputType.DateTime, "input[type=datetime-local]")]
    [InlineData(InputType.Duration, "input[placeholder='hh:mm:ss']")]
    [InlineData(InputType.Choice, "select")]
    [InlineData(InputType.WebAddress, "input[type=url]")]
    [InlineData(InputType.TimeZone, "input[list]")]
    [InlineData(InputType.Secret, "input[type=password]")]
    [InlineData(InputType.EmailAddress, "input[type=email]")]
    [InlineData(InputType.Money, "#run-input-value-currency")]
    [InlineData(InputType.SeveralChoices, "[role=group] input[type=checkbox]")]
    [InlineData(InputType.List, "textarea")]
    [InlineData(InputType.Rows, "[role=group].ui-input-rows button")]
    public void Every_type_has_its_own_control(InputType type, string selector)
    {
        var form = Show(Model(Field(type)));

        form.FindAll(selector).Should().NotBeEmpty();
    }

    [Fact]
    public void No_type_is_left_out_of_the_list_above() =>
        Enum.GetValues<InputType>().Should().HaveCount(18, "a new type needs a control and a line in Every_type_has_its_own_control");

    [Fact]
    public void Each_field_is_tied_to_its_label_help_limits_and_note()
    {
        var field = new InputField { Name = "rows", Type = InputType.WholeNumber, Label = "Most rows", Help = "Stops after this many.", Min = 1L, Max = 500L };
        var form = Show(Model(field, new InputStartingValue(7L, InputSources.Setting)));

        var input = form.Find("input");
        form.Find("label").GetAttribute("for").Should().Be(input.Id);
        input.GetAttribute("aria-describedby")!.Split(' ').Select(id => form.Find("#" + id).TextContent).Should().Equal(
            "Stops after this many.", "From 1 to 500.", "From the integration's saved setting. A change here is for this run only.");
    }

    [Fact]
    public void Choices_are_shown_by_their_labels_and_sent_by_their_values()
    {
        var model = Model(new InputField { Name = "mode", Type = InputType.Choice, Choices = [new("a", "First"), new("b")] });
        var form = Show(model);

        form.FindAll("option").Select(o => o.TextContent).Should().Equal("None", "First", "b");
        form.Find("select").Change("a");

        model.EnteredValues().Should().BeEquivalentTo(new Dictionary<string, object?> { ["mode"] = "a" });
    }

    [Fact]
    public void A_form_that_is_sent_unchanged_enters_nothing()
    {
        var model = new InputFormModel(
            Spec(Field(InputType.WholeNumber, "rows"), Field(InputType.YesNo, "strict"), new InputField { Name = "exact", Type = InputType.Decimal, Default = 0.10m }, Field(InputType.Text, "none")),
            new Dictionary<string, InputStartingValue>
            {
                ["rows"] = new(7L, InputSources.Setting), ["strict"] = new(Json("false"), InputSources.Setting), ["exact"] = new(0.10m, InputSources.Default),
            });
        var form = Show(model);

        model.TrySend().Should().BeTrue();
        model.EnteredValues().Should().BeEmpty();
        model.HasChanges.Should().BeFalse();
        form.Find("#run-input-rows").GetAttribute("value").Should().Be("7");
    }

    /// <summary>The value then stays when the setting changes later. Comparing it with the setting could not tell the two apart.</summary>
    [Fact]
    public void A_value_chosen_equal_to_the_setting_is_entered()
    {
        var model = Model(Field(InputType.YesNo), new InputStartingValue(true, InputSources.Setting));
        var form = Show(model);

        form.Find("input[value=true]").Change("true");

        model.EnteredValues().Should().BeEquivalentTo(new Dictionary<string, object?> { ["value"] = true });
    }

    [Theory]
    [InlineData(InputType.Text, "Ada", "Bob")]
    [InlineData(InputType.LongText, "Ada", "Bob")]
    [InlineData(InputType.WholeNumber, "7", "9")]
    [InlineData(InputType.Decimal, "0.5", "0.7")]
    [InlineData(InputType.YesNo, "true", "false")]
    [InlineData(InputType.Date, "2026-01-31", "2026-02-01")]
    [InlineData(InputType.Time, "14:30:00", "15:00:00")]
    [InlineData(InputType.DateTime, "2026-01-31T14:30:00+00:00", "2026-02-01T14:30:00+00:00")]
    [InlineData(InputType.Duration, "01:30:00", "02:00:00")]
    [InlineData(InputType.Choice, "a", "b")]
    [InlineData(InputType.WebAddress, "https://a.example", "https://b.example")]
    [InlineData(InputType.TimeZone, "Europe/London", "Europe/Paris")]
    [InlineData(InputType.EmailAddress, "a@example.com", "b@example.com")]
    [InlineData(InputType.Money, "1.50", "2.50")]
    [InlineData(InputType.SeveralChoices, "[\"a\"]", "[\"b\"]")]
    [InlineData(InputType.List, "[\"a\"]", "[\"b\"]")]
    [InlineData(InputType.Rows, "[{\"name\":\"a\"}]", "[{\"name\":\"b\"}]")]
    public void Every_type_can_go_back_to_the_setting(InputType type, string setting, string saved)
    {
        var model = new InputFormModel(
            Spec(Field(type)),
            new Dictionary<string, InputStartingValue> { ["value"] = new(setting, InputSources.Setting) },
            new Dictionary<string, JsonElement> { ["value"] = Json(JsonSerializer.Serialize(saved)) });
        var form = Show(model);
        model.EnteredValues().Should().ContainKey("value");

        form.FindAll("button").Single(b => b.TextContent == "Use the setting").Click();

        model.Text("value").Should().Be(setting);
        model.EnteredValues().Should().BeEmpty();
        model.ChangedValues().Should().BeEquivalentTo(new Dictionary<string, object?> { ["value"] = null });
        form.FindAll("button").Select(b => b.TextContent).Should().NotContain("Use the setting", "the setting is used already");
    }

    /// <summary>A browser reports nothing when the button that is chosen already is chosen again, so there is a button for it.</summary>
    [Fact]
    public void A_value_from_the_setting_can_be_kept_where_it_is_saved_for_later()
    {
        var model = Model(Field(InputType.YesNo), new InputStartingValue(true, InputSources.Setting));
        Show(model).FindAll("button").Should().BeEmpty("a single run gives the same result either way");
        var form = Render<InputForm>(p => p.Add(f => f.Model, model).Add(f => f.OffersKeep, true));

        form.FindAll("button").Single(b => b.TextContent == "Keep this value").Click();

        model.EnteredValues().Should().BeEquivalentTo(new Dictionary<string, object?> { ["value"] = true });
        form.FindAll("button").Select(b => b.TextContent).Should().Equal("Use the setting");
    }

    [Fact]
    public void A_time_that_the_clock_skips_is_shown_as_the_time_that_is_used_also_when_it_is_typed_twice()
    {
        var model = Model(Field(InputType.DateTime));
        var form = Render<InputForm>(p => p.Add(f => f.Model, model).Add(f => f.TimeZone, London));
        form.Find("input").Change("2026-03-29T02:30");
        var before = form.Find("input").GetAttribute("blazor:elementReference");

        form.Find("input").Change("2026-03-29T01:30");

        form.Find("input").GetAttribute("value").Should().Be("2026-03-29T02:30:00");
        form.Find("input").GetAttribute("blazor:elementReference").Should().NotBeNullOrEmpty().And.NotBe(before, "the browser keeps what was typed in a box that is not drawn again");
    }

    /// <summary>The picker is drawn again to drop what is left in it, and the cursor must not stay with the old one.</summary>
    [Fact]
    public void The_cursor_goes_to_the_picker_that_is_drawn_when_the_setting_is_used_again()
    {
        var form = Show(Model(Field(InputType.Time), new InputStartingValue("14:30:00", InputSources.Setting)));
        var before = form.Find("input").GetAttribute("blazor:elementReference");
        form.Find("input").Change("");

        form.FindAll("button").Single(b => b.TextContent == "Use the setting").Click();

        var now = form.Find("input").GetAttribute("blazor:elementReference");
        now.Should().NotBe(before);
        JSInterop.Invocations.Last(i => i.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase)).Arguments[0]
            .Should().BeOfType<Microsoft.AspNetCore.Components.ElementReference>().Which.Id.Should().Be(now);
    }

    /// <summary>A browser reports a date with one part missing as empty. Writing that back would wipe the other parts.</summary>
    [Theory]
    [InlineData(InputType.Date, "2026-01-31", "2026-01-31")]
    [InlineData(InputType.Time, "14:30:05", "14:30:05")]
    [InlineData(InputType.DateTime, "2026-01-31T14:30:05+00:00", "2026-01-31T14:30:05")]
    public void A_picker_with_a_part_missing_is_no_value_but_keeps_its_other_parts(InputType type, string setting, string shown)
    {
        var model = Model(Field(type), new InputStartingValue(setting, InputSources.Setting));
        var form = Show(model);
        var before = form.Find("input").GetAttribute("blazor:elementReference");

        form.Find("input").Change("");

        model.Text("value").Should().BeEmpty();
        form.Find("input").GetAttribute("value").Should().Be(shown, "an attribute that does not change leaves the box alone");
        form.FindAll("button").Single(b => b.TextContent == "Use the setting").Click();
        model.Text("value").Should().Be(setting);
        form.Find("input").GetAttribute("value").Should().Be(shown);
        form.Find("input").GetAttribute("blazor:elementReference").Should().NotBe(before, "the box is drawn again to show the value");
    }

    [Fact]
    public void A_problem_is_quiet_while_typing_and_announced_once_the_form_is_sent()
    {
        var form = Show(Model(Field(InputType.WholeNumber)));
        form.Find("input").Input("x");
        form.Find(".text-error").GetAttribute("role").Should().Be("status");

        form.InvokeAsync(() => form.Instance.TrySendAsync());

        form.Find(".text-error").GetAttribute("role").Should().Be("alert");
    }

    [Theory]
    [InlineData("14:30:05.1234567", "14:30:05.123")]
    [InlineData("2:30 PM", "2:30 PM")]
    public void A_time_is_shown_as_the_picker_can_show_it_and_not_guessed(string saved, string shown) =>
        Show(new InputFormModel(Spec(Field(InputType.Time)), saved: new Dictionary<string, JsonElement> { ["value"] = Json($"\"{saved}\"") }))
            .Find("input").GetAttribute("value").Should().Be(shown);

    [Theory]
    [InlineData("0001-01-01T00:00")]
    [InlineData("9999-12-31T23:59")]
    [InlineData("nonsense")]
    public void A_date_that_is_only_half_typed_is_no_value(string typed)
    {
        var model = Model(Field(InputType.DateTime));
        var form = Render<InputForm>(p => p.Add(f => f.Model, model).Add(f => f.TimeZone, TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo")));

        form.Find("input").Change(typed);

        model.EnteredValues().Should().BeEmpty();
    }

    [Fact]
    public void Limits_of_a_date_and_time_are_named_on_the_operators_clock()
    {
        var model = Model(new InputField { Name = "value", Type = InputType.DateTime, Min = new DateTimeOffset(2026, 7, 1, 8, 0, 0, TimeSpan.Zero) });
        var form = Render<InputForm>(p => p.Add(f => f.Model, model).Add(f => f.TimeZone, London));

        form.Find("#run-input-value-limits").TextContent.Should().Be("2026-07-01 09:00:00 (Europe/London) or more.");
        form.Find("input").GetAttribute("min").Should().Be("2026-07-01T09:00:00");
    }

    [Fact]
    public void A_yes_or_no_without_a_setting_can_be_cleared()
    {
        var model = Model(Field(InputType.YesNo));
        var form = Show(model);
        form.FindAll("input[checked]").Should().BeEmpty("nothing was chosen yet");

        form.Find("input[value=false]").Change("false");
        model.EnteredValues()["value"].Should().Be(false);
        form.FindAll("button").Single(b => b.TextContent == "Clear").Click();

        model.EnteredValues().Should().BeEmpty();
        form.FindAll("input[checked]").Should().BeEmpty("the form shows what will be sent");
    }

    [Fact]
    public void Going_back_to_the_default_right_after_one_change_shows_the_default()
    {
        var form = Show(Model(Field(InputType.YesNo), new InputStartingValue(true, InputSources.Default)));
        form.Find("input[value=false]").Change("false");

        form.FindAll("button").Single(b => b.TextContent == "Use the default").Click();

        form.FindAll("input[checked]").Should().ContainSingle().Which.GetAttribute("value").Should().Be("true");
    }

    [Theory]
    [InlineData(InputSources.Setting, "Left empty, so the integration's saved setting is used: Ada.")]
    [InlineData(InputSources.Default, "Left empty, so the default is used: Ada.")]
    public void An_emptied_field_uses_the_setting_or_default_again(string source, string note)
    {
        var model = Model(new InputField { Name = "value", Type = InputType.Text, Required = true }, new InputStartingValue("Ada", source));
        var form = Show(model);

        form.Find("input").Input("");

        form.Find("#run-input-value-note").TextContent.Should().Be(note);
        model.EnteredValues().Should().BeEmpty();
        model.TrySend().Should().BeTrue("the server uses the value in its place");
    }

    [Fact]
    public void A_required_field_is_asked_for_only_after_the_operator_has_been_there_or_sends_the_form()
    {
        var model = new InputFormModel(Spec(
            new InputField { Name = "first", Type = InputType.Text, Label = "First", Required = true },
            new InputField { Name = "second", Type = InputType.Text, Label = "Second", Required = true }));
        var form = Show(model);
        form.FindAll(".text-error").Should().BeEmpty();
        model.Missing.Should().Equal("First", "Second");

        form.Find("#run-input-second").Input("x");
        form.Find("#run-input-second").Input("");
        form.FindAll(".text-error").Select(e => e.TextContent).Should().Equal("Second is required.");

        form.InvokeAsync(() => form.Instance.TrySendAsync());
        form.FindAll(".text-error").Select(e => e.TextContent).Should().Equal("First is required.", "Second is required.");
        form.Find("#run-input-first").GetAttribute("aria-invalid").Should().Be("true");
        JSInterop.Invocations.Should().ContainSingle(i => i.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase), "the cursor goes to the first problem");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0.12345678901234567890123456789012345")]
    [InlineData("99999999999999999999")]
    public void Text_that_is_not_a_whole_number_is_kept_as_typed_and_refused(string typed)
    {
        var model = Model(Field(InputType.WholeNumber));
        var form = Show(model);

        form.Find("input").Input(typed);

        model.Text("value").Should().Be(typed);
        form.FindAll(".text-error").Should().ContainSingle();
        model.TrySend().Should().BeFalse();
    }

    [Fact]
    public void Long_numbers_are_not_rounded()
    {
        var model = new InputFormModel(Spec(Field(InputType.WholeNumber, "whole"), Field(InputType.Decimal, "exact")));
        model.Enter("whole", "9007199254740993");
        model.Enter("exact", "0.10");

        model.EnteredValues().Should().BeEquivalentTo(new Dictionary<string, object?> { ["whole"] = 9007199254740993L, ["exact"] = 0.10m });
        JsonSerializer.Serialize(model.EnteredValues()).Should().Contain("0.10");
    }

    /// <summary>The operator sees and types their own clock. What is sent names the moment, so another clock reads the same one.</summary>
    [Theory]
    [InlineData("2026-07-01T10:00", "2026-07-01T10:00:00+01:00", "summer time")]
    [InlineData("2026-01-01T10:00", "2026-01-01T10:00:00+00:00", "winter time")]
    [InlineData("2026-10-25T01:30", "2026-10-25T01:30:00+00:00", "the clock shows it twice, and the later one is meant")]
    [InlineData("2026-03-29T01:30", "2026-03-29T02:30:00+01:00", "the clock skips it, so it moves forward")]
    public void A_date_and_time_is_typed_on_the_operators_clock(string typed, string sent, string why)
    {
        var model = Model(Field(InputType.DateTime));
        var form = Render<InputForm>(p => p.Add(f => f.Model, model).Add(f => f.TimeZone, London));

        form.Find("input").Change(typed);

        model.EnteredValues()["value"].Should().Be(sent, why);
        form.Markup.Should().Contain("Europe/London");
    }

    [Fact]
    public void A_moment_saved_on_another_clock_is_shown_on_the_operators_clock_and_stays_as_saved()
    {
        var model = new InputFormModel(Spec(Field(InputType.DateTime)), saved: new Dictionary<string, JsonElement> { ["value"] = Json("\"2026-07-01T10:00:00+02:00\"") });
        var form = Render<InputForm>(p => p.Add(f => f.Model, model).Add(f => f.TimeZone, London));

        form.Find("input").GetAttribute("value").Should().Be("2026-07-01T09:00:00");
        model.ChangedValues().Should().BeEmpty();
        model.EnteredValues()["value"].Should().Be("2026-07-01T10:00:00+02:00");
    }

    [Fact]
    public void A_saved_value_that_no_longer_fits_is_shown_and_does_not_stop_other_changes()
    {
        var model = new InputFormModel(
            Spec(Field(InputType.WholeNumber, "rows"), Field(InputType.Text, "name")),
            saved: new Dictionary<string, JsonElement> { ["rows"] = Json("\"many\""), ["name"] = Json("\"Ada\"") });
        var form = Show(model);

        form.Find("#run-input-rows").GetAttribute("value").Should().Be("many");
        form.FindAll(".text-error").Should().ContainSingle();
        model.Enter("name", "Bob");
        model.TrySend().Should().BeTrue("the damaged value was not touched");
        model.ChangedValues().Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Bob" });

        form.FindAll("button").Single(b => b.TextContent == "Clear").Click();
        model.ChangedValues().Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Bob", ["rows"] = null });
    }

    [Theory]
    [InlineData(InputType.YesNo)]
    [InlineData(InputType.Choice)]
    [InlineData(InputType.Date)]
    [InlineData(InputType.Time)]
    [InlineData(InputType.DateTime)]
    public void A_picker_that_cannot_show_a_saved_value_says_what_it_is(InputType type)
    {
        var model = new InputFormModel(Spec(Field(type)), saved: new Dictionary<string, JsonElement> { ["value"] = Json("\"perhaps\"") });

        Show(model).Markup.Should().Contain("perhaps");
    }

    [Fact]
    public void A_setting_that_cannot_be_used_is_named_until_a_value_is_entered()
    {
        var model = Model(Field(InputType.WholeNumber), new InputStartingValue(null, null, "The setting 'rows' cannot be used."));
        var form = Show(model);
        form.Markup.Should().Contain("The setting 'rows' cannot be used.");

        form.Find("input").Input("9");

        form.Markup.Should().NotContain("cannot be used");
    }

    [Fact]
    public void A_secret_is_never_listed_with_the_values_and_is_forgotten_once_saved()
    {
        var model = new InputFormModel(Spec(new InputField { Name = "value", Type = InputType.Secret, Required = true }));
        model.Missing.Should().Equal("value");
        model.Enter("value", "hunter2");

        model.EnteredValues().Should().BeEmpty();
        model.ChangedValues().Should().BeEmpty();
        model.EnteredSecrets().Should().BeEquivalentTo(new Dictionary<string, string> { ["value"] = "hunter2" });

        model.MarkSaved();
        model.Text("value").Should().BeEmpty();
        model.Missing.Should().BeEmpty("it is stored now");
        Show(model).Find("input").GetAttribute("placeholder").Should().Be("Stored. Leave empty to keep it");
    }

    [Fact]
    public void Saving_makes_the_new_values_the_ones_to_compare_with()
    {
        var model = Model(Field(InputType.Text));
        model.Enter("value", "Ada");
        model.HasChanges.Should().BeTrue();

        model.MarkSaved();

        model.HasChanges.Should().BeFalse();
        model.ChangedValues().Should().BeEmpty();
        model.EnteredValues().Should().ContainKey("value");
    }

    [Fact]
    public void Inputs_that_Apperture_supplies_are_not_asked_for()
    {
        var model = new InputFormModel(Spec(Field(InputType.Text, "name"), new InputField { Name = "retry", Type = InputType.YesNo, PlatformSupplied = true }));

        Show(model).FindAll("[id^=run-input-]").Should().ContainSingle();
    }

    /// <summary>The form uses the server's own check, so both must give the same answer for whatever is typed.</summary>
    [Theory]
    [MemberData(nameof(Typed))]
    public void The_form_and_the_server_accept_and_refuse_the_same_values(InputType type, string text)
    {
        var field = type switch
        {
            InputType.WholeNumber => new InputField { Name = "value", Type = type, Min = 1L, Max = 10L },
            InputType.Decimal => new InputField { Name = "value", Type = type, Max = 1.5m },
            InputType.Text => new InputField { Name = "value", Type = type, MinLength = 2, MaxLength = 4 },
            InputType.Date => new InputField { Name = "value", Type = type, Min = new DateOnly(2026, 1, 1) },
            _ => Field(type),
        };
        var model = Model(field);
        model.Enter("value", text);

        // As it arrives at the server: written as JSON and read back.
        var sent = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(model.EnteredValues()))!;
        var server = Spec(field).Check(sent.ToDictionary(v => v.Key, v => (object?)v.Value), InputCheckOptions.Launch);

        model.TrySend().Should().Be(server.IsValid);
        if (!server.IsValid)
            model.Problems.Select(p => p.Message).Should().Equal(server.Problems.Select(p => p.Message));
    }

    public static TheoryData<InputType, string> Typed() => new()
    {
        { InputType.WholeNumber, "1" }, { InputType.WholeNumber, "0" }, { InputType.WholeNumber, "11" }, { InputType.WholeNumber, "1.5" }, { InputType.WholeNumber, "one" }, { InputType.WholeNumber, " 5 " },
        { InputType.Decimal, "1.5" }, { InputType.Decimal, "1.51" }, { InputType.Decimal, "1,5" }, { InputType.Decimal, "0.12345678901234567890123456789012345" },
        { InputType.Text, "ab" }, { InputType.Text, "a" }, { InputType.Text, "abcde" },
        { InputType.Date, "2026-01-01" }, { InputType.Date, "2025-12-31" }, { InputType.Date, "01/02/2026" },
        { InputType.Time, "14:30" }, { InputType.Time, "25:00" },
        { InputType.DateTime, "2026-01-31T14:30:00+00:00" }, { InputType.DateTime, "2026-01-31T14:30:00" },
        { InputType.Duration, "01:30:00" }, { InputType.Duration, "30" },
        { InputType.Choice, "a" }, { InputType.Choice, "A" }, { InputType.Choice, "z" },
        { InputType.WebAddress, "https://example.com" }, { InputType.WebAddress, "example.com" }, { InputType.WebAddress, "https://me:pw@example.com" },
        { InputType.TimeZone, "Europe/London" }, { InputType.TimeZone, "Mars/Olympus" },
        { InputType.YesNo, "true" }, { InputType.YesNo, "perhaps" },
        { InputType.EmailAddress, "ada@example.com" }, { InputType.EmailAddress, "ada" }, { InputType.EmailAddress, "a@example.com;b@example.com" },
        { InputType.Money, "1.50" }, { InputType.Money, "1.505" }, { InputType.Money, "$1" },
        { InputType.SeveralChoices, "[\"b\",\"A\"]" }, { InputType.SeveralChoices, "[\"z\"]" },
        { InputType.List, "[\"one\",\"\"]" }, { InputType.List, "one" },
        { InputType.Rows, "[{\"name\":\"a\"},{}]" }, { InputType.Rows, "[{\"other\":\"a\"}]" }, { InputType.Rows, "[1]" },
    };

    private IRenderedComponent<InputForm> Show(InputFormModel model) => Render<InputForm>(p => p.Add(f => f.Model, model));

    private static InputFormModel Model(InputField field, InputStartingValue? starting = null) =>
        new(Spec(field), starting is null ? null : new Dictionary<string, InputStartingValue> { [field.Name] = starting });

    private static InputSpecification Spec(params InputField[] fields) => new("test", 1, fields);

    private static InputField Field(InputType type, string name = "value") =>
        new()
        {
            Name = name,
            Type = type,
            Choices = type is InputType.Choice or InputType.SeveralChoices ? [new("a", "First"), new("b", "Second")] : [],
            Currency = type == InputType.Money ? "USD" : null,
            Decimals = type == InputType.Money ? 2 : null,
            ItemType = type == InputType.List ? InputType.Text : null,
            Columns = type == InputType.Rows ? [new() { Name = "name", Type = InputType.Text }] : [],
        };

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
