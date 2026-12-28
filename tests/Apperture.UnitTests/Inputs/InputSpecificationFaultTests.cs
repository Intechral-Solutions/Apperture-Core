using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>Every rule that makes a description unusable, each shown with the one mistake it catches.</summary>
public sealed class InputSpecificationFaultTests
{
    public static TheoryData<string, InputField, string> FaultyFields() => new()
    {
        { "blank name", Field(""), "has a name that is not usable" },
        { "name with a space", Field("full name"), "has a name that is not usable" },
        { "reserved name", Field("__apperture"), "reserved for Apperture" },
        { "unknown type", Field("a", (InputType)99), "has a type that Apperture does not know" },
        { "range on text", new InputField { Name = "a", Type = InputType.Text, Max = 5L }, "smallest or largest value, which this type of input does not support" },
        { "range of the wrong type", new InputField { Name = "a", Type = InputType.Decimal, Max = 5L }, "smallest or largest value of the wrong type" },
        { "empty range", new InputField { Name = "a", Type = InputType.WholeNumber, Min = 5L, Max = 4L }, "smallest value 5 is above its largest value 4" },
        { "length on a number", new InputField { Name = "a", Type = InputType.WholeNumber, MaxLength = 5 }, "length limit, which only text supports" },
        { "length nothing meets", new InputField { Name = "a", Type = InputType.Text, MaxLength = 0 }, "length limit that no text can meet" },
        { "empty length range", new InputField { Name = "a", Type = InputType.Text, MinLength = 5, MaxLength = 4 }, "shortest length 5 is above its longest length 4" },
        { "no choices", Field("a", InputType.Choice), "nothing to choose from" },
        { "blank choice", Choice("North", " "), "choice that is blank" },
        { "repeated choice", Choice("North", "north"), "lists the choice 'North' more than once" },
        { "choices on text", new InputField { Name = "a", Type = InputType.Text, Choices = [new InputChoice("x")] }, "lists choices, which only a choice input supports" },
        { "required with a default", new InputField { Name = "a", Type = InputType.WholeNumber, Required = true, Default = 1L }, "is required and also has a default" },
        { "default of the wrong type", new InputField { Name = "a", Type = InputType.WholeNumber, Default = "1" }, "default of the wrong type" },
        { "default outside its limits", new InputField { Name = "a", Type = InputType.WholeNumber, Min = 1L, Default = 0L }, "default that is not allowed: it must be 1 or more" },
        { "default that is no choice", new InputField { Name = "a", Type = InputType.Choice, Choices = [new InputChoice("x")], Default = "y" }, "default that is not allowed: it must be one of: x" },
    };

    [Theory]
    [MemberData(nameof(FaultyFields))]
    public void One_faulty_field_gives_one_fault_that_names_it(string mistake, InputField field, string expected)
    {
        var spec = new InputSpecification("test", 1, [field, Field("sound")]);

        var fault = spec.Faults.Should().ContainSingle(mistake).Which;
        fault.Field.Should().Be(field.Name);
        fault.Message.Should().StartWith($"Input '{field.Name}'").And.Contain(expected);
    }

    [Fact]
    public void Names_that_differ_only_in_capitals_are_the_same_name() =>
        new InputSpecification("test", 1, [Field("name"), Field("Name")]).Faults
            .Should().ContainSingle().Which.Message.Should().Contain("declared more than once");

    [Fact]
    public void An_id_and_a_version_are_needed() =>
        new InputSpecification(" ", 0, []).Faults.Should().HaveCount(2);

    [Fact]
    public void A_faulty_description_cannot_be_used()
    {
        var spec = new InputSpecification("test", 1, [Field("a", InputType.Choice)]);

        var check = () => spec.Check(null, InputCheckOptions.Launch);
        var save = () => spec.ToJson();

        check.Should().Throw<InputSpecificationException>().WithMessage("*'test'*'a'*");
        save.Should().Throw<InputSpecificationException>();
    }

    public static TheoryData<Type, string> FaultyClasses() => new()
    {
        { typeof(UsesDouble), "has the type Double, which is not supported. Use decimal" },
        { typeof(UsesDateTime), "has the type DateTime, which is not supported. Use DateTimeOffset" },
        { typeof(UsesList), "which is not supported" },
        { typeof(LongNumber), "asks for long text, but it is not plain text" },
        { typeof(NumberChoices), "lists choices, which only a text property supports" },
        { typeof(EnumChoices), "but its enum already does" },
        { typeof(RequiredAndOptional), "marked both required and optional" },
        { typeof(NoSetter), "has no public setter" },
        { typeof(NoGetter), "Input 'value' cannot be described, because its property has no getter" },
        { typeof(ThrowingGetter), "Input 'value' cannot be described, because reading its starting value failed: no luck" },
        { typeof(NotPublic), "Input 'value' cannot be used, because its property is not a public instance property" },
        { typeof(InheritsNotPublic), "Input 'value' cannot be used, because its property is not a public instance property" },
        { typeof(LimitTooLarge), "largest value of 5000000000, which its type Int32 cannot hold" },
        { typeof(LimitTooSmall), "smallest value of -1, which its type Byte cannot hold" },
        { typeof(RangeOnText), "smallest value, which this type of input does not support" },
        { typeof(UnreadableRange), "has a smallest value of 'soon', which must be written as" },
        { typeof(NoEmptyConstructor), "must be a class with a public constructor that takes no arguments" },
        { typeof(ThrowingConstructor), "Its constructor failed: no luck" },
    };

    [Theory]
    [MemberData(nameof(FaultyClasses))]
    public void A_class_that_cannot_describe_inputs_says_why(Type type, string expected) =>
        InputSpecification.For(type).Faults.Should().Contain(f => f.Message.Contains(expected));

    private static InputField Field(string name, InputType type = InputType.Text) => new() { Name = name, Type = type };

    private static InputField Choice(params string[] values) =>
        new() { Name = "a", Type = InputType.Choice, Choices = values.Select(v => new InputChoice(v)).ToList() };

    private enum Speed
    {
        Fast,
    }

    private sealed class UsesDouble
    {
        public double Value { get; init; }
    }

    private sealed class UsesDateTime
    {
        public DateTime Value { get; init; }
    }

    private sealed class UsesList
    {
        public List<string>? Value { get; init; }
    }

    private sealed class LongNumber
    {
        [Input(LongText = true)]
        public int? Value { get; init; }
    }

    private sealed class NumberChoices
    {
        [InputChoices("1", "2")]
        public int? Value { get; init; }
    }

    private sealed class EnumChoices
    {
        [InputChoices("Fast")]
        public Speed? Value { get; init; }
    }

    private sealed class RequiredAndOptional
    {
        [Input(Optional = true)]
        public required string Value { get; init; }
    }

    private sealed class NoSetter
    {
        [Input]
        public string Value { get; } = "";
    }

    private sealed class NoGetter
    {
        private string? _value;

        public string? Value
        {
            set => _value = value;
        }

        public override string ToString() => _value ?? "";
    }

    private sealed class ThrowingGetter
    {
        public string? Value
        {
            get => throw new InvalidOperationException("no luck");
            init { }
        }
    }

    private class NotPublic
    {
        [Input]
        private string? Value { get; init; }

        public override string ToString() => Value ?? "";
    }

    private sealed class InheritsNotPublic : NotPublic;

    private sealed class LimitTooLarge
    {
        [InputRange(0, 5_000_000_000)]
        public int? Value { get; init; }
    }

    private sealed class LimitTooSmall
    {
        [InputRange(-1, 5)]
        public byte? Value { get; init; }
    }

    private sealed class RangeOnText
    {
        [InputRange(Min = "1")]
        public string? Value { get; init; }
    }

    private sealed class UnreadableRange
    {
        [InputRange(Min = "soon")]
        public DateOnly? Value { get; init; }
    }

    private sealed class NoEmptyConstructor(string value)
    {
        public string Value { get; init; } = value;
    }

    private sealed class ThrowingConstructor
    {
        public ThrowingConstructor() => throw new InvalidOperationException("no luck");

        public string? Value { get; init; }
    }
}
