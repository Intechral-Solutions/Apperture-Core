using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>What a class declares, and what a step gets back when it reads that class.</summary>
public sealed class InputClassTests
{
    [Fact]
    public void A_class_describes_every_type_in_the_order_it_is_written()
    {
        var spec = InputSpecification.For<EveryType>();

        spec.Faults.Should().BeEmpty();
        spec.Id.Should().Be("test.every");
        spec.Version.Should().Be(3);
        spec.Fields.Select(f => (f.Name, f.Type)).Should().Equal(
            ("name", InputType.Text), ("notes", InputType.LongText), ("count", InputType.WholeNumber), ("small", InputType.WholeNumber),
            ("amount", InputType.Decimal), ("dryRun", InputType.YesNo), ("day", InputType.Date), ("start", InputType.Time),
            ("moment", InputType.DateTime), ("wait", InputType.Duration), ("region", InputType.Choice), ("mode", InputType.Choice));
    }

    [Fact]
    public void Labels_help_limits_and_choices_come_from_the_attributes()
    {
        var spec = InputSpecification.For<EveryType>();

        spec.Find("name").Should().Match<InputField>(f => f.Label == "Full name" && f.Help == "As on the passport." && f.MinLength == 2 && f.MaxLength == 40);
        spec.Find("dryRun")!.Label.Should().Be("Dry run", "the property name is the label when none is written");
        spec.Find("count").Should().Match<InputField>(f => f.Min!.Equals(1L) && f.Max!.Equals(9L));
        spec.Find("amount").Should().Match<InputField>(f => f.Min!.Equals(0.01m) && f.Max == null);
        spec.Find("small").Should().Match<InputField>(f => f.Min!.Equals((long)int.MinValue) && f.Max!.Equals((long)int.MaxValue), "an int cannot hold more");
        spec.Find("region")!.Choices.Select(c => c.Value).Should().Equal("North", "South");
        spec.Find("mode")!.Choices.Select(c => c.Value).Should().Equal("Fast", "Careful");
    }

    [Fact]
    public void What_must_be_answered_follows_from_the_property()
    {
        var fields = InputSpecification.For<Presence>().Fields.ToDictionary(f => f.Name);

        fields["mandatory"].Required.Should().BeTrue();
        fields["untouchedText"].Required.Should().BeTrue();
        fields["untouchedNumber"].Required.Should().BeTrue();
        fields["nullableText"].Required.Should().BeFalse();
        fields["nullableNumber"].Required.Should().BeFalse();
        fields["withDefault"].Should().Match<InputField>(f => !f.Required && f.Default!.Equals(5L));
        fields["flag"].Should().Match<InputField>(f => !f.Required && f.Default!.Equals(false));
        fields["zeroIsFine"].Should().Match<InputField>(f => !f.Required && f.Default!.Equals(0L));
        fields.Should().NotContainKey("readOnly");
    }

    [Fact]
    public void A_step_reads_the_typed_values_and_keeps_starting_values_for_the_rest()
    {
        var values = new Dictionary<string, object?>
        {
            ["name"] = "Ada", ["count"] = 9007199254740993L, ["small"] = 7L, ["amount"] = 0.1m, ["day"] = new DateOnly(2026, 1, 31),
            ["mode"] = "careful", ["another step's value"] = 1,
        };

        var inputs = values.ReadInputs<EveryType>();

        inputs.Name.Should().Be("Ada");
        inputs.Count.Should().Be(9007199254740993L);
        inputs.Small.Should().Be(7);
        inputs.Amount.Should().Be(0.1m);
        inputs.Day.Should().Be(new DateOnly(2026, 1, 31));
        inputs.Mode.Should().Be(Speed.Careful);
        inputs.Notes.Should().BeNull();
        inputs.Wait.Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void Reading_reports_every_unreadable_value_at_once()
    {
        var values = new Dictionary<string, object?> { ["count"] = "many", ["small"] = long.MaxValue, ["mode"] = "sideways" };

        var read = () => values.ReadInputs<EveryType>();

        read.Should().Throw<InputReadException>().Which.Problems.Select(p => p.Field).Should().Equal("count", "small", "mode");
    }

    [Fact]
    public void Inherited_inputs_come_first() =>
        InputSpecification.For<Derived>().Fields.Select(f => f.Name).Should().Equal("shared", "own");

    private enum Speed
    {
        Fast,
        Careful,
    }

    [InputSpec("test.every", Version = 3)]
    private sealed class EveryType
    {
        [Input(Label = "Full name", Help = "As on the passport.")]
        [InputLength(40, Min = 2)]
        public string Name { get; init; } = "";

        [Input(LongText = true)]
        public string? Notes { get; init; }

        [InputRange(1, 9)]
        public long Count { get; init; }

        public int Small { get; init; }

        [InputRange(Min = "0.01")]
        public decimal? Amount { get; init; }

        public bool DryRun { get; init; }

        public DateOnly? Day { get; init; }

        public TimeOnly? Start { get; init; }

        public DateTimeOffset? Moment { get; init; }

        public TimeSpan Wait { get; init; } = TimeSpan.FromMinutes(5);

        [InputChoices("North", "South")]
        public string? Region { get; init; }

        public Speed Mode { get; init; } = Speed.Careful;
    }

    private sealed class Presence
    {
        public required string? Mandatory { get; init; }

        public string UntouchedText { get; init; } = "";

        public int UntouchedNumber { get; init; }

        public string? NullableText { get; init; }

        public int? NullableNumber { get; init; }

        public int WithDefault { get; init; } = 5;

        public bool Flag { get; init; }

        [Input(Optional = true)]
        public int ZeroIsFine { get; init; }

        public string ReadOnly => UntouchedText;
    }

    private class Base
    {
        public string? Shared { get; init; }
    }

    private sealed class Derived : Base
    {
        public string? Own { get; init; }
    }
}
