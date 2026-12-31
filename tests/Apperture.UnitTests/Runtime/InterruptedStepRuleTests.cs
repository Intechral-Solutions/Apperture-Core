using Apperture.Core.Domain.Workflow;
using Apperture.Persistence.SqlServer;
using Apperture.RuntimePlane.Engine.Claims;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Runtime;

public sealed class InterruptedStepRuleTests
{
    private const string Interrupted = WorkflowLifecycleStatusNames.Interrupted;

    /// <summary>Each attempt is i (interrupted), r (interrupted, then repeated by an operator) or d (interrupted, then confirmed as done).</summary>
    [Theory]
    [InlineData("", 0, "Run")]
    [InlineData("i", 0, "Hold")]
    [InlineData("i", 1, "Run")]
    [InlineData("ii", 1, "Hold")]
    [InlineData("iii", 3, "Run")]
    [InlineData("iiii", 3, "Hold")]
    [InlineData("r", 0, "Run")]
    [InlineData("ri", 0, "Hold")]
    [InlineData("rrrriii", 3, "Run")]
    [InlineData("rrrriiii", 3, "Hold")]
    [InlineData("d", 0, "Skip")]
    [InlineData("iid", 3, "Skip")]
    public void The_attempts_and_the_modules_rule_decide_what_happens(string attempts, int repeats, string expected)
    {
        var rows = attempts.Select((x, i) => (IStepAttempt)new WorkflowStepInstanceEntity
        {
            WorkflowInstanceId = "i-1", StepName = "Load", Attempt = i + 1, Status = Interrupted,
            Decision = x switch { 'r' => StepDecisionNames.Repeat, 'd' => StepDecisionNames.Done, _ => null }
        }).ToList();

        InterruptedRuns.Decide(rows, repeats).ToString().Should().Be(expected);
    }
}
