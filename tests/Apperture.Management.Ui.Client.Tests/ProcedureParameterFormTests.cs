using System.Text.Json;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Molecules;
using Apperture.Management.Ui.Shared;
using Bunit;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>The launch form sends what the operator typed: no number is rounded, and a default is there before anything is typed.</summary>
public sealed class ProcedureParameterFormTests : BunitContext
{
    [Fact]
    public void Defaults_of_every_type_are_filled_in()
    {
        var values = new Dictionary<string, object?>();

        ProcedureParameterForm.SeedValues(
            [
                Field("whole", "int", "9007199254740993"),
                Field("exact", "decimal", "0.10"),
                Field("flag", "bool", "true"),
                Field("name", "string", "\"Ada\""),
                Field("day", "date", "\"2026-01-31\""),
                Field("start", "time", "\"14:30:00\""),
                Field("wait", "duration", "\"01:30:00\""),
                Field("moment", "datetime", "\"2026-01-31T14:30:00+02:00\""),
                Field("none", "string", null),
            ],
            values);

        values.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["whole"] = 9007199254740993L,
            ["exact"] = 0.10m,
            ["flag"] = true,
            ["name"] = "Ada",
            ["day"] = "2026-01-31",
            ["start"] = "14:30:00",
            ["wait"] = "01:30:00",
            ["moment"] = "2026-01-31T14:30:00+02:00",
        });
    }

    [Theory]
    [InlineData("int", "9007199254740993", 9007199254740993L)]
    [InlineData("int", "abc", "abc")]
    [InlineData("int", "0.12345678901234567890123456789012345", "0.12345678901234567890123456789012345")]
    [InlineData("decimal", "0.12345678901234567890123456789012345", "0.12345678901234567890123456789012345")]
    [InlineData("decimal", "0.10", "0.10")]
    public void A_typed_number_is_kept_as_it_was_typed(string type, string typed, object expected)
    {
        var values = new Dictionary<string, object?>();
        var form = Render<ProcedureParameterForm>(p => p.Add(c => c.Fields, [Field("n", type, null)]).Add(c => c.Values, values));

        form.Find("input[type=number]").Change(typed);

        values["n"].Should().Be(expected);
    }

    [Fact]
    public void Choices_and_help_are_shown()
    {
        var values = new Dictionary<string, object?>();
        var field = Field("mode", "enum", null) with { AllowedValues = ["inline", "withheld"], Help = "How a failure looks." };
        var form = Render<ProcedureParameterForm>(p => p.Add(c => c.Fields, [field]).Add(c => c.Values, values));

        form.Markup.Should().Contain("How a failure looks.");
        form.Find("select").Change("withheld");

        values["mode"].Should().Be("withheld");
    }

    [Fact]
    public void A_form_that_is_sent_unchanged_enters_nothing()
    {
        IntegrationProcedureParameterFieldDto[] fields =
        [
            Field("rows", "int", "7") with { DefaultSource = "setting" }, Field("strict", "bool", "false") with { DefaultSource = "default" },
            Field("exact", "decimal", "0.10") with { DefaultSource = "default" }, Field("none", "string", null),
        ];
        var values = new Dictionary<string, object?>();
        ProcedureParameterForm.SeedValues(fields, values);

        ProcedureParameterForm.EnteredValues(fields, values).Should().BeEmpty();
    }

    [Fact]
    public void Only_a_value_that_differs_from_what_would_be_used_is_entered()
    {
        IntegrationProcedureParameterFieldDto[] fields = [Field("rows", "int", "7") with { DefaultSource = "setting" }, Field("strict", "bool", "true"), Field("name", "string", null)];
        var values = new Dictionary<string, object?>();
        ProcedureParameterForm.SeedValues(fields, values);
        var form = Render<ProcedureParameterForm>(p => p.Add(c => c.Fields, fields).Add(c => c.Values, values));

        form.Find("input[type=checkbox]").Change(false);
        form.Find("input[type=text]").Input("Ada");

        ProcedureParameterForm.EnteredValues(fields, values).Should().BeEquivalentTo(new Dictionary<string, object?> { ["strict"] = false, ["name"] = "Ada" });
    }

    /// <summary>What a schedule holds stays entered when the setting later has the same value, so a change of the setting does not change it.</summary>
    [Fact]
    public void A_value_entered_before_stays_entered_until_it_is_changed()
    {
        IntegrationProcedureParameterFieldDto[] fields = [Field("rows", "int", "7") with { DefaultSource = "setting" }];
        var before = Saved("""{"rows":7}""");
        var values = new Dictionary<string, object?>();
        ProcedureParameterForm.SeedValues(fields, values, before);

        ProcedureParameterForm.EnteredValues(fields, values, before).Should().Equal(new Dictionary<string, object?> { ["rows"] = 7L });
        values.Remove("rows");
        ProcedureParameterForm.EnteredValues(fields, values, before).Should().BeEmpty();
    }

    [Fact]
    public void The_form_says_when_a_value_comes_from_a_setting_and_when_it_replaces_one()
    {
        var values = new Dictionary<string, object?>();
        IntegrationProcedureParameterFieldDto[] fields = [Field("rows", "int", "7") with { DefaultSource = "setting" }];
        ProcedureParameterForm.SeedValues(fields, values);
        var form = Render<ProcedureParameterForm>(p => p.Add(c => c.Fields, fields).Add(c => c.Values, values));

        form.Markup.Should().Contain("From the integration's saved setting. A change here is for this run only.");
        form.Find("input[type=number]").Change("9");

        form.Markup.Should().Contain("Used for this run instead of the integration's saved setting, 7.");
    }

    /// <summary>Text, like a number, returns to what a run would use when it is emptied, and the form says so.</summary>
    [Theory]
    [InlineData("setting", "Left empty, so the integration's saved setting is used: Ada.")]
    [InlineData("default", "Left empty, so the default is used: Ada.")]
    public void An_emptied_field_uses_the_setting_or_default_again(string source, string note)
    {
        IntegrationProcedureParameterFieldDto[] fields = [Field("name", "string", "\"Ada\"") with { DefaultSource = source, Required = true }];
        var values = new Dictionary<string, object?>();
        ProcedureParameterForm.SeedValues(fields, values);
        var form = Render<ProcedureParameterForm>(p => p.Add(c => c.Fields, fields).Add(c => c.Values, values));

        form.Find("input").Input("");

        form.Find("#run-input-name-note").TextContent.Should().Be(note);
        ProcedureParameterForm.EnteredValues(fields, values).Should().BeEmpty();
        ProcedureLaunchOperatorUiHelpers.ValidateProcedureParameters(fields, values).Should().BeEmpty("the server uses the value in its place");
    }

    [Fact]
    public void A_saved_choice_that_no_longer_exists_is_not_shown_and_is_named()
    {
        IntegrationProcedureParameterFieldDto[] fields = [Field("mode", "enum", null) with { AllowedValues = ["slow", "Steady"] }];
        var values = new Dictionary<string, object?>();

        ProcedureParameterForm.SeedValues(fields, values, Saved("""{"mode":"fast"}"""));
        values.Should().BeEmpty();
        ProcedureParameterForm.UnusableNames(fields, Saved("""{"mode":"fast"}""")).Should().Equal("mode");
        ProcedureParameterForm.ChangedValues(fields, values, Saved("""{"mode":"fast"}""")).Should().BeEmpty("nobody touched it");

        ProcedureParameterForm.UnusableNames(fields, Saved("""{"mode":"steady"}""")).Should().BeEmpty("capital letters do not matter");
    }

    [Fact]
    public void Each_field_is_tied_to_its_label_help_and_note()
    {
        IntegrationProcedureParameterFieldDto[] fields = [Field("rows", "int", "7") with { DefaultSource = "setting", Help = "The most rows." }];
        var values = new Dictionary<string, object?>();
        ProcedureParameterForm.SeedValues(fields, values);

        var form = Render<ProcedureParameterForm>(p => p.Add(c => c.Fields, fields).Add(c => c.Values, values));

        var input = form.Find("input");
        form.Find("label").GetAttribute("for").Should().Be(input.Id);
        input.GetAttribute("aria-describedby")!.Split(' ').Select(id => form.Find("#" + id).TextContent)
            .Should().Equal("The most rows.", "From the integration's saved setting. A change here is for this run only.");
    }

    [Fact]
    public void A_setting_that_cannot_be_used_is_named_until_a_value_is_entered()
    {
        var values = new Dictionary<string, object?>();
        IntegrationProcedureParameterFieldDto[] fields = [Field("rows", "int", null) with { Problem = "The setting 'rows' cannot be used." }];
        var form = Render<ProcedureParameterForm>(p => p.Add(c => c.Fields, fields).Add(c => c.Values, values));

        form.Markup.Should().Contain("The setting 'rows' cannot be used.");
        form.Find("input[type=number]").Change("9");

        form.Markup.Should().NotContain("cannot be used");
    }

    private static Dictionary<string, JsonElement> Saved(string json) => JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static IntegrationProcedureParameterFieldDto Field(string key, string type, string? defaultJson) =>
        new(key, type, false, null, null, null, null, null, null, defaultJson);
}
