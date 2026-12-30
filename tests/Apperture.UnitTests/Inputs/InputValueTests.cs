using System.Text.Json;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>What each type accepts, from .NET values and from JSON, and the exact value that comes out.</summary>
public sealed class InputValueTests
{
    public static TheoryData<InputType, string, object> ReadFromJson() => new()
    {
        { InputType.Text, "\"  kept as typed \"", "  kept as typed " },
        { InputType.LongText, "\"one\\ntwo\"", "one\ntwo" },
        { InputType.WholeNumber, "25", 25L },
        { InputType.WholeNumber, "\"25\"", 25L },
        { InputType.WholeNumber, "25.0", 25L },
        { InputType.WholeNumber, "1e3", 1000L },
        { InputType.WholeNumber, "9007199254740993", 9007199254740993L }, // one more than a double can tell apart
        { InputType.WholeNumber, "9223372036854775807", long.MaxValue },
        { InputType.WholeNumber, "-9223372036854775808", long.MinValue },
        { InputType.Decimal, "0.1", 0.1m },
        { InputType.Decimal, "\"0.1\"", 0.1m },
        { InputType.Decimal, "12345678901234567890.123456789", 12345678901234567890.123456789m },
        { InputType.Decimal, "7", 7m },
        { InputType.YesNo, "true", true },
        { InputType.YesNo, "\"False\"", false },
        { InputType.Date, "\"2026-01-31\"", new DateOnly(2026, 1, 31) },
        { InputType.Time, "\"14:30\"", new TimeOnly(14, 30) },
        { InputType.Time, "\"14:30:05.25\"", new TimeOnly(14, 30, 5, 250) },
        { InputType.DateTime, "\"2026-01-31T14:30:00+02:00\"", new DateTimeOffset(2026, 1, 31, 14, 30, 0, TimeSpan.FromHours(2)) },
        { InputType.DateTime, "\"2026-01-31T14:30:00Z\"", new DateTimeOffset(2026, 1, 31, 14, 30, 0, TimeSpan.Zero) },
        { InputType.Duration, "\"01:30:00\"", TimeSpan.FromMinutes(90) },
        { InputType.Duration, "\"2.00:00:01\"", new TimeSpan(2, 0, 0, 1) },
        { InputType.Choice, "\"NORTH\"", "North" },
        { InputType.WebAddress, "\"https://example.test/api\"", "https://example.test/api" },
        { InputType.TimeZone, "\"Europe/London\"", "Europe/London" },
    };

    [Theory]
    [MemberData(nameof(ReadFromJson))]
    public void Json_becomes_the_exact_typed_value(InputType type, string json, object expected)
    {
        var result = Check(type, JsonSerializer.Deserialize<JsonElement>(json));

        result.Problems.Should().BeEmpty();
        result.Values["value"].Should().BeOfType(expected.GetType()).And.Be(expected);
        if (expected is DateTimeOffset moment)
            ((DateTimeOffset)result.Values["value"]!).Offset.Should().Be(moment.Offset, "the offset the operator wrote is part of the value");
    }

    [Theory]
    [MemberData(nameof(ReadFromJson))]
    public void A_typed_value_survives_being_saved_and_read_back(InputType type, string json, object expected)
    {
        _ = json;
        var saved = JsonSerializer.Serialize(new Dictionary<string, object?> { ["value"] = expected });

        var read = InputReading.ReadAcceptedRequest(saved, Spec(type));

        read!["value"].Should().BeOfType(expected.GetType()).And.Be(expected);
    }

    [Theory]
    [InlineData(InputType.Text, "5", "must be text.")]
    [InlineData(InputType.Text, "[\"a\"]", "must be text.")]
    [InlineData(InputType.WholeNumber, "2.5", "must be a whole number.")]
    [InlineData(InputType.WholeNumber, "\"ten\"", "must be a whole number.")]
    [InlineData(InputType.WholeNumber, "\"1,000\"", "must be a whole number.")]
    [InlineData(InputType.WholeNumber, "true", "must be a whole number.")]
    [InlineData(InputType.WholeNumber, "9223372036854775808", "larger or smaller than a whole number can be")]
    [InlineData(InputType.Decimal, "\"abc\"", "must be a number.")]
    [InlineData(InputType.Decimal, "0.12345678901234567890123456789012345", "more digits than can be kept exactly")]
    [InlineData(InputType.YesNo, "1", "must be true or false.")]
    [InlineData(InputType.YesNo, "\"yes\"", "must be true or false.")]
    [InlineData(InputType.Date, "\"31/01/2026\"", "must be written as yyyy-MM-dd")]
    [InlineData(InputType.Date, "\"2026-02-30\"", "must be written as yyyy-MM-dd")]
    [InlineData(InputType.Time, "\"2pm\"", "must be written as HH:mm")]
    [InlineData(InputType.DateTime, "\"2026-01-31T14:30:00\"", "must be written as date, time and offset")]
    [InlineData(InputType.Duration, "\"30\"", "must be written as [days.]hh:mm:ss")]
    [InlineData(InputType.Choice, "\"West\"", "must be one of: North, South.")]
    [InlineData(InputType.WebAddress, "\"example.test\"", "a full web address")]
    [InlineData(InputType.WebAddress, "\"file:///etc/hosts\"", "a full web address")]
    [InlineData(InputType.TimeZone, "\"Mars/Olympus\"", "a time zone name")]
    [InlineData(InputType.Choice, "{}", "must be one of its choices.")]
    public void A_value_of_the_wrong_kind_is_refused_and_says_why(InputType type, string json, string reason)
    {
        var result = Check(type, JsonSerializer.Deserialize<JsonElement>(json));

        result.Problems.Should().ContainSingle().Which.Should().Match<InputProblem>(p => p.Field == "value" && p.Message.Contains(reason));
        result.Values.Should().NotContainKey("value");
    }

    [Theory]
    [InlineData(InputType.WholeNumber)]
    [InlineData(InputType.Decimal)]
    [InlineData(InputType.YesNo)]
    [InlineData(InputType.Date)]
    [InlineData(InputType.Choice)]
    public void Blank_text_means_nothing_was_given(InputType type) =>
        Check(type, "  ").Should().Match<InputCheckResult>(r => r.IsValid && !r.Values.ContainsKey("value"));

    [Fact]
    public void Empty_optional_text_stays_empty_text() => Check(InputType.Text, "").Values["value"].Should().Be("");

    [Fact]
    public void Net_numbers_are_accepted_without_rounding()
    {
        Check(InputType.WholeNumber, 7).Values["value"].Should().Be(7L);
        Check(InputType.WholeNumber, 7.0).Values["value"].Should().Be(7L);
        Check(InputType.Decimal, 0.1).Values["value"].Should().Be(0.1m);
        Check(InputType.WholeNumber, 7.5m).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Without_a_description_json_keeps_its_natural_types()
    {
        const string saved = """{"text":"5","whole":9007199254740993,"exact":0.10,"flag":true,"none":null,"list":[1]}""";

        var values = InputReading.ReadAcceptedRequest(saved, null)!;

        values["text"].Should().Be("5");
        values["whole"].Should().Be(9007199254740993L);
        values["exact"].Should().Be(0.10m);
        values["flag"].Should().Be(true);
        values["none"].Should().BeNull();
        values["list"].Should().BeOfType<JsonElement>("no .NET type can be guessed for a list");
    }

    private static InputCheckResult Check(InputType type, object? value) =>
        Spec(type).Check(new Dictionary<string, object?> { ["value"] = value }, InputCheckOptions.Launch);

    private static InputSpecification Spec(InputType type) =>
        new("test", 1,
        [
            new InputField
            {
                Name = "value",
                Type = type,
                Choices = type == InputType.Choice ? [new InputChoice("North"), new InputChoice("South")] : [],
            },
        ]);
}
