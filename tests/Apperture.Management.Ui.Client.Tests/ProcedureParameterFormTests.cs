using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Molecules;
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

    private static IntegrationProcedureParameterFieldDto Field(string key, string type, string? defaultJson) =>
        new(key, type, false, null, null, null, null, null, null, defaultJson);
}
