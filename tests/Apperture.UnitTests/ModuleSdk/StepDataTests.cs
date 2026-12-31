using Apperture.Core.Application.Execution;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.ModuleSdk;

public sealed class StepDataTests
{
    private sealed record Batch(string Id, IReadOnlyList<int> Rows);

    [Fact]
    public void What_was_saved_is_read_back()
    {
        var batch = new Batch("b-1", [1, 2]);

        StepData.FromJson<Batch>("Load", StepData.ToJson(batch)).Should().BeEquivalentTo(batch);
    }

    [Fact]
    public void Data_over_the_limit_is_refused()
    {
        var save = () => StepData.ToJson(new Batch(new string('x', StepData.MaxBytes), []));

        save.Should().Throw<InvalidOperationException>().WithMessage("*64 KB*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    public void Missing_data_names_the_step(string? json)
    {
        var read = () => StepData.FromJson<Batch>("Load", json);

        read.Should().Throw<StepDataMissingException>().Which.StepName.Should().Be("Load");
    }
}
