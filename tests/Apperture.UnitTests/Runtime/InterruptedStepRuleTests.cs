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
    [InlineData("", false, "Run")]
    [InlineData("i", false, "Hold")]
    [InlineData("i", true, "Run")]
    [InlineData("ii", true, "Run")]
    [InlineData("iii", true, "Hold")]
    [InlineData("r", false, "Run")]
    [InlineData("ri", false, "Hold")]
    [InlineData("rrrii", true, "Run")]
    [InlineData("rrriii", true, "Hold")]
    [InlineData("d", false, "Skip")]
    [InlineData("iid", true, "Skip")]
    public void The_attempts_and_the_modules_rule_decide_what_happens(string attempts, bool safeToRepeat, string expected)
    {
        var rows = attempts.Select((x, i) => (IStepAttempt)new WorkflowStepInstanceEntity
        {
            WorkflowInstanceId = "i-1", StepName = "Load", Attempt = i + 1, Status = Interrupted,
            Decision = x switch { 'r' => StepDecisionNames.Repeat, 'd' => StepDecisionNames.Done, _ => null }
        }).ToList();

        InterruptedRuns.Decide(rows, safeToRepeat).ToString().Should().Be(expected);
    }
}
