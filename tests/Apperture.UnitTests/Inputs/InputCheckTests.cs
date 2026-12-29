using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>What a launch refuses, and what is let through when Apperture repeats or starts a run itself.</summary>
public sealed class InputCheckTests
{
    [Theory]
    [InlineData(InputType.Text)]
    [InlineData(InputType.LongText)]
    [InlineData(InputType.WholeNumber)]
    [InlineData(InputType.Decimal)]
    [InlineData(InputType.YesNo)]
    [InlineData(InputType.Date)]
    [InlineData(InputType.Time)]
    [InlineData(InputType.DateTime)]
    [InlineData(InputType.Duration)]
    [InlineData(InputType.Choice)]
    public void No_message_repeats_the_value_that_was_refused(InputType type)
    {
        const string marker = "private-marker";
        var spec = new InputSpecification("test", 1,
        [
            new InputField
            {
                Name = "a",
                Type = type,
                MaxLength = type is InputType.Text or InputType.LongText ? 3 : null,
                Choices = type == InputType.Choice ? [new InputChoice("x")] : [],
            },
        ]);

        var check = spec.Check(new Dictionary<string, object?> { ["a"] = marker, ["b"] = marker }, InputCheckOptions.Launch);

        check.Problems.Should().HaveCount(2);
        check.Message.Should().NotContain(marker);
    }

    private static readonly InputSpecification Spec = new("test", 1,
    [
        new InputField { Name = "name", Type = InputType.Text, Label = "Full name", Required = true, MaxLength = 5 },
        new InputField { Name = "count", Type = InputType.WholeNumber, Default = 3L, Min = 1L, Max = 10L },
        new InputField { Name = "retryMode", Type = InputType.YesNo, Default = false, PlatformSupplied = true },
    ]);

    [Fact]
    public void A_good_launch_returns_typed_values_with_defaults_filled_in() =>
        Check(InputCheckOptions.Launch, ("name", "Ada")).Values
            .Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Ada", ["count"] = 3L });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_required_input_must_be_answered(string? given) =>
        Check(InputCheckOptions.Launch, ("name", given)).Message.Should().Be("Full name (name) is required.");

    [Fact]
    public void A_launch_names_every_problem_at_once()
    {
        var result = Check(InputCheckOptions.Launch, ("name", "Augusta"), ("count", 11), ("nmae", "x"), ("retryMode", true));

        result.IsValid.Should().BeFalse();
        result.Problems.Select(p => p.Field).Should().BeEquivalentTo("name", "count", "nmae", "retryMode");
        result.Message.Should().Contain("must be 5 characters or fewer").And.Contain("must be 10 or less")
            .And.Contain("'nmae' is not an input that is accepted here").And.Contain("'retryMode' is set by Apperture");
    }

    [Fact]
    public void Apperture_itself_may_set_what_an_operator_may_not() =>
        Check(InputCheckOptions.PlatformStart, ("name", "Ada"), ("retryMode", true)).Values["retryMode"].Should().Be(true);

    [Fact]
    public void A_retry_drops_a_name_that_is_no_longer_an_input_but_applies_the_limits()
    {
        Check(InputCheckOptions.Retry, ("name", "Ada"), ("old", 1)).Should().Match<InputCheckResult>(r => r.IsValid && !r.Values.ContainsKey("old"));
        Check(InputCheckOptions.Retry, ("name", "Augusta")).IsValid.Should().BeFalse();
        Check(InputCheckOptions.Retry).IsValid.Should().BeFalse("the required name is missing");
    }

    [Fact]
    public void An_accepted_run_is_not_failed_by_a_limit_that_changed_since()
    {
        var result = Check(InputCheckOptions.AcceptedRun, ("name", "Augusta"), ("count", 11), ("old", 1));

        result.Values.Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Augusta", ["count"] = 11L });
        Check(InputCheckOptions.AcceptedRun).IsValid.Should().BeTrue("a schedule starts runs without values");
        Check(InputCheckOptions.AcceptedRun, ("count", "many")).IsValid.Should().BeFalse("a step cannot use a value it cannot read");
    }

    private static InputCheckResult Check(InputCheckOptions options, params (string Name, object? Value)[] values) =>
        Spec.Check(values.ToDictionary(v => v.Name, v => v.Value), options);
}
