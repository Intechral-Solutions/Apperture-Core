using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Audit;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Workflow;
using Apperture.Persistence.SqlServer;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using static Apperture.IntegrationTests.Audit.AuditRecorderTestSupport;

namespace Apperture.IntegrationTests;

/// <summary>What happens to a run whose step was interrupted, up to an operator's decision and after it.</summary>
public sealed partial class StartRequestClaimSqlServerTests
{
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task An_interrupted_step_with_no_rule_holds_the_run(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.SafeToRepeat = false;
        await bench.SeedAsync();
        await InterruptAsync(bench, bench.StepNames[^1], step => step.BeginGroupAsync());
        var calls = new List<string>();

        await ContinueAsync(bench, calls);

        calls.Should().BeEmpty();
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("held");
        state.Steps[^1].Should().Be($"{bench.StepNames[^1]}:interrupted:{bench.FirstAttempt}");
        state.Lifecycle.Should().Equal("started", "recovered", "held");
        state.Groups.Should().Equal("Failed");
        state.ClaimedBy.Should().BeNull();
        (await HoldReasonAsync(bench)).Should().Be(RunHoldReasonNames.Interrupted);
        (await bench.Worker("C", (_, _) => Task.CompletedTask).TryClaimAsync()).Should().BeFalse("only an operator can let the run go on");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public Task A_step_that_is_safe_to_repeat_is_held_after_three_repeats(bool workflow, bool rcsi) => IsHeldAfterAsync(workflow, rcsi, null, 3);

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 4)]
    [InlineData(false, 4)]
    public Task A_module_sets_how_often_a_step_repeats(bool workflow, int limit) => IsHeldAfterAsync(workflow, rcsi: true, limit, limit);

    private static async Task IsHeldAfterAsync(bool workflow, bool rcsi, int? limit, int repeats)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.RepeatLimit = limit;
        await bench.SeedAsync();
        for (var i = 0; i <= repeats; i++) // The first attempt and its repeats.
            await InterruptAsync(bench, bench.FirstStep);
        var calls = new List<string>();

        await ContinueAsync(bench, calls);

        calls.Should().BeEmpty();
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("held");
        state.Steps.Should().Equal(Enumerable.Range(bench.FirstAttempt, repeats + 1).Select(x => $"{bench.FirstStep}:interrupted:{x}"));
        (await HoldReasonAsync(bench)).Should().Be(RunHoldReasonNames.InterruptedRepeatedly);

        // A decision starts the count again.
        await DecideAsync(bench, new HeldStepDecision(bench.FirstStep, bench.FirstAttempt + repeats, StepDecisionNames.Repeat, null));
        await InterruptAsync(bench, bench.FirstStep);
        await ContinueAsync(bench, calls);

        calls.Should().Equal(bench.StepNames);
        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_step_that_cannot_tell_holds_the_run_although_it_is_safe_to_repeat(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var worker = bench.Worker("A", async (step, _) =>
        {
            await step.EmitAsync(PlatformEventSeverities.Info);
            await step.EmitAsync(PlatformEventSeverities.Warning);
            throw new StepOutcomeUnknownException("The bank did not answer. Look for batch 7.");
        });
        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("held");
        state.Steps.Should().Equal($"{bench.FirstStep}:interrupted:{bench.FirstAttempt}");
        state.Events.Should().Equal([PlatformEventSeverities.Warning], "nothing may announce work that is in doubt");
        state.Lifecycle.Should().Equal("started", "held");
        (await HoldReasonAsync(bench)).Should().Be(RunHoldReasonNames.OutcomeUnknown);
        (await bench.Scratch.ScalarAsync<string>($"SELECT Error FROM {Kind(workflow)}StepInstances")).Should().Be("The bank did not answer. Look for batch 7.");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task An_operator_lets_the_step_run_again(bool workflow, bool rcsi)
    {
        await using var bench = await HeldAtFirstStepAsync(workflow, rcsi);

        var user = await DecideAsync(bench, new HeldStepDecision(bench.FirstStep, bench.FirstAttempt, StepDecisionNames.Repeat, "The file was not there."));

        var row = (await bench.Scratch.RowsAsync($"SELECT Action, Actor, Details FROM AuditLogs WHERE TargetId = N'{Run}'")).Should().ContainSingle().Which;
        row["Action"].Should().Be(workflow ? AuditActionNames.WorkflowRunHeldStepDecided : AuditActionNames.OperationRunHeldStepDecided);
        row["Actor"].Should().Be(user);
        row["Details"].Should().BeOfType<string>().Which.Should().Contain("The file was not there.");
        (await bench.Scratch.ScalarAsync<string>($"SELECT DecidedBy FROM {Kind(workflow)}StepInstances")).Should().Be(user);
        (await HoldReasonAsync(bench)).Should().BeNull();

        var calls = new List<string>();
        await ContinueAsync(bench, calls);
        calls.Should().Equal(bench.StepNames);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Steps.Take(2).Should().Equal($"{bench.FirstStep}:interrupted:{bench.FirstAttempt}", $"{bench.FirstStep}:completed:{bench.FirstAttempt + 1}");
        state.Lifecycle.Should().Equal("started", "recovered", "held", "step_repeat_chosen", "resumed", "completed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task An_operator_confirms_that_the_step_is_done(bool workflow, bool rcsi)
    {
        await using var bench = await HeldAtFirstStepAsync(workflow, rcsi);
        await DecideAsync(bench, new HeldStepDecision(bench.FirstStep, bench.FirstAttempt, StepDecisionNames.Done, "The file is in the archive."));
        var calls = new List<string>();

        await ContinueAsync(bench, calls);

        calls.Should().Equal(bench.StepNames[1..], "a confirmed step does not run again");
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Steps[0].Should().Be($"{bench.FirstStep}:interrupted:{bench.FirstAttempt}", "the history keeps what happened");
        state.Lifecycle.Should().Equal("started", "recovered", "held", "step_confirmed", "resumed", "completed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_decision_counts_only_for_the_attempt_that_the_operator_saw(bool workflow, bool rcsi)
    {
        await using var bench = await HeldAtFirstStepAsync(workflow, rcsi);
        var seen = new HeldStepDecision(bench.FirstStep, bench.FirstAttempt, StepDecisionNames.Repeat, null);
        var other = () => DecideAsync(bench, seen with { StepName = "another" });
        var again = () => DecideAsync(bench, seen);

        await other.Should().ThrowAsync<InvalidOperationException>();
        (await bench.ReadAsync()).Statuses.Should().AllBe("held");
        await again.Should().NotThrowAsync();
        await again.Should().ThrowAsync<InvalidOperationException>("the run is no longer held");

        await InterruptAsync(bench, bench.FirstStep);
        await ContinueAsync(bench, []);
        (await bench.ReadAsync()).Statuses.Should().AllBe("held");
        await again.Should().ThrowAsync<InvalidOperationException>("another attempt was interrupted since");

        (await bench.Scratch.ScalarAsync<int>($"SELECT COUNT(*) FROM AuditLogs WHERE TargetId = N'{Run}'")).Should().Be(1, "a refused decision changes nothing");
    }

    /// <summary>An operation's step is named after the operation. A module that renames it must not make an interrupted attempt look like another step's.</summary>
    [Theory]
    [InlineData(StepDecisionNames.Repeat, false)]
    [InlineData(StepDecisionNames.Repeat, true)]
    [InlineData(StepDecisionNames.Done, false)]
    [InlineData(StepDecisionNames.Done, true)]
    public async Task An_operation_that_was_renamed_after_the_interruption_is_held(string decision, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow: false, rcsi);
        bench.SafeToRepeat = false;
        await bench.SeedAsync();
        await InterruptAsync(bench, "Act");
        bench.OperationName = "Act now";
        var calls = new List<string>();

        await ContinueAsync(bench, calls);

        calls.Should().BeEmpty();
        (await bench.ReadAsync()).Statuses.Should().AllBe("held");
        (await bench.Scratch.ScalarAsync<string>("SELECT CurrentStepName FROM OperationInstances")).Should().Be("Act", "the operator decides about the attempt there was");

        await DecideAsync(bench, new HeldStepDecision("Act", 0, decision, "Checked."));
        await ContinueAsync(bench, calls);

        var repeated = decision == StepDecisionNames.Repeat;
        calls.Should().Equal(repeated ? ["Act now"] : Array.Empty<string>());
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Steps.Should().Equal(repeated ? ["Act:interrupted:0", "Act now:completed:1"] : ["Act:interrupted:0"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_operation_that_was_renamed_after_the_decision_keeps_it(bool rcsi)
    {
        await using var bench = await HeldAtFirstStepAsync(workflow: false, rcsi);
        await DecideAsync(bench, new HeldStepDecision("Act", 0, StepDecisionNames.Done, "Checked."));
        bench.OperationName = "Act now";
        var calls = new List<string>();

        await ContinueAsync(bench, calls);

        calls.Should().BeEmpty("a confirmed step does not run again");
        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    /// <summary>
    /// A worker has written that the run is held and has not committed yet. A park that arrives now must wait for it: no worker takes a held run,
    /// so the request would stay open.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_park_that_arrives_while_the_run_is_being_held_is_refused(bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow: true, rcsi);
        bench.SafeToRepeat = false;
        await bench.SeedAsync();
        await InterruptAsync(bench, bench.FirstStep);

        var park = await HoldWhileAsync(bench, () => ParkAsync(bench));

        park.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Contain("not eligible for park from status 'held'");
        (await bench.ReadAsync()).Statuses.Should().AllBe("held");
        (await bench.Scratch.ScalarAsync<int>("SELECT COUNT(*) FROM WorkflowExternalControlRequests")).Should().Be(0);
    }

    /// <summary>The other order: the park has read the run and is about to be saved when the worker comes to the step it must hold.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_park_that_is_being_saved_is_not_left_open_by_a_hold(bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow: true, rcsi);
        bench.SafeToRepeat = false;
        await bench.SeedAsync();
        await InterruptAsync(bench, bench.FirstStep);
        var worker = bench.Worker("B", (_, _) => Task.CompletedTask);
        (await worker.TryClaimAsync()).Should().BeTrue();
        Task? work = null;
        var saving = new BeforeSaving(async _ =>
        {
            work = Task.Run(() => worker.ProcessAsync());
            await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(2)));
        }) { Armed = true };

        await ParkAsync(bench, saving);
        await work!;

        saving.Fired.Should().Be(1);
        (await bench.ReadAsync()).Statuses.Should().OnlyContain(x => x == "held" || x == "parked");
        (await bench.Scratch.ScalarAsync<int>("SELECT COUNT(*) FROM WorkflowExternalControlRequests WHERE Status = N'queued'"))
            .Should().Be(0, "no worker would ever answer it");
    }

    /// <summary>A worker has written that the run is held and has not committed yet when someone cancels the run.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_cancel_that_arrives_while_the_run_is_being_held_ends_it(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.SafeToRepeat = false;
        await bench.SeedAsync();
        await InterruptAsync(bench, bench.FirstStep);

        var cancel = await HoldWhileAsync(bench, () => CancelAsync(bench, workflow));

        cancel.Should().BeNull();
        await ShouldBeCancelledAsync(bench);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_cancel_that_is_being_saved_is_not_left_open_by_a_hold(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.SafeToRepeat = false;
        await bench.SeedAsync();
        await InterruptAsync(bench, bench.FirstStep);
        var worker = bench.Worker("B", (_, _) => Task.CompletedTask);
        (await worker.TryClaimAsync()).Should().BeTrue();
        Task? work = null;
        var saving = new BeforeSaving(async _ =>
        {
            work = Task.Run(() => worker.ProcessAsync());
            await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(2)));
        }) { Armed = true };

        await CancelAsync(bench, workflow, saving);
        await work!;

        saving.Fired.Should().Be(1);
        (await bench.ReadAsync()).Statuses.Should().AllBe("cancelled");
        (await bench.Worker("C", (_, _) => Task.CompletedTask).TryClaimAsync()).Should().BeFalse();
    }

    [Theory]
    [InlineData(StepDecisionNames.Repeat, false)]
    [InlineData(StepDecisionNames.Repeat, true)]
    [InlineData(StepDecisionNames.Done, true)]
    public async Task One_decision_answers_the_attempts_under_every_name_of_an_operation(string decision, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow: false, rcsi);
        await bench.SeedAsync();
        await InterruptAsync(bench, "Act");
        bench.OperationName = "Act now";
        await InterruptAsync(bench, "Act now");
        bench.SafeToRepeat = false;
        var calls = new List<string>();
        await ContinueAsync(bench, calls);
        calls.Should().BeEmpty();
        (await bench.ReadAsync()).Steps.Should().Equal("Act:interrupted:0", "Act now:interrupted:1");

        await DecideAsync(bench, new HeldStepDecision("Act now", 1, decision, "Checked."));
        await ContinueAsync(bench, calls);

        calls.Should().Equal(decision == StepDecisionNames.Repeat ? ["Act now"] : Array.Empty<string>());
        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    /// <summary>Two people choose differently, each on a connection of their own. One counts, and the other is told.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Of_two_decisions_at_the_same_time_one_counts(bool workflow, bool rcsi)
    {
        await using var bench = await HeldAtFirstStepAsync(workflow, rcsi);
        var decisions = new[] { StepDecisionNames.Repeat, StepDecisionNames.Done }
            .Select(x => new HeldStepDecision(bench.FirstStep, bench.FirstAttempt, x, "Checked."))
            .Select(x => Record.ExceptionAsync(() => Task.Run(() => DecideAsync(bench, x))));

        var errors = await Task.WhenAll(decisions);

        errors.Count(x => x is null).Should().Be(1);
        errors.Single(x => x is not null).Should().BeOfType<InvalidOperationException>();
        (await bench.Scratch.ScalarAsync<int>($"SELECT COUNT(*) FROM AuditLogs WHERE TargetId = N'{Run}'")).Should().Be(1);
        (await bench.ReadAsync()).Lifecycle.Count(x => x is "step_repeat_chosen" or "step_confirmed").Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Someone_who_may_not_control_the_run_decides_nothing(bool workflow)
    {
        await using var bench = await HeldAtFirstStepAsync(workflow, rcsi: true);
        var user = NewUserId();
        await bench.Scratch.AddUserAsync(user, NewUsername("reader"));
        await using var db = bench.Scratch.NewDb();
        var service = new HeldRunService(db, new Rights(allowed: false), new Rights(allowed: false), NewUnit(db, new Principal(user)));

        var decide = () => service.DecideAsync(
            new OperationRunId(Run), new HeldStepDecision(bench.FirstStep, bench.FirstAttempt, StepDecisionNames.Repeat, null)).AsTask();

        await decide.Should().ThrowAsync<UnauthorizedAccessException>();
        (await bench.ReadAsync()).Statuses.Should().AllBe("held");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_cancel_ends_a_held_run_at_once(bool workflow, bool rcsi)
    {
        await using var bench = await HeldAtFirstStepAsync(workflow, rcsi);

        await CancelAsync(bench, workflow);

        await ShouldBeCancelledAsync(bench);
        (await HoldReasonAsync(bench)).Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancel_ends_a_parked_run_at_once(bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow: true, rcsi);
        await bench.SeedAsync();
        var worker = bench.Worker("A", (_, _) => bench.RequestControlAsync(WorkflowExternalControlKindNames.Park));
        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();
        (await bench.ReadAsync()).Statuses.Should().AllBe("parked");
        await bench.RequestControlAsync(WorkflowExternalControlKindNames.Resume);

        await CancelAsync(bench, workflow: true);

        await ShouldBeCancelledAsync(bench);
        (await bench.Scratch.ScalarAsync<int>("SELECT COUNT(*) FROM WorkflowExternalControlRequests WHERE Status = N'queued'"))
            .Should().Be(0, "the resume that was asked for first has nothing left to do");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_cancel_asked_for_before_the_hold_wins(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.SafeToRepeat = false;
        await bench.SeedAsync();
        await InterruptAsync(bench, bench.FirstStep);
        await bench.RequestCancelAsync();

        await ContinueAsync(bench, []);

        (await bench.ReadAsync()).Statuses.Should().AllBe("cancelled");
    }

    /// <summary>The second step runs on another worker. The first one was interrupted once, after it had saved something else.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_step_reads_what_an_earlier_step_saved(bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow: true, rcsi);
        await bench.SeedAsync();
        await InterruptAsync(bench, "one", step =>
        {
            step.Context.SaveStepData(new Batch("lost", step.Context.Attempt));
            return Task.CompletedTask;
        });
        await InterruptAsync(bench, "two", _ => Task.CompletedTask, others: step => step.Context.SaveStepData(new Batch("kept", step.Context.Attempt)));
        Batch? read = null;
        var last = bench.Worker("B", async (step, stop) => read = await step.Context.ReadStepDataAsync<Batch>("one", stop));

        (await last.TryClaimAsync()).Should().BeTrue();
        await last.ProcessAsync();

        read.Should().Be(new Batch("kept", 2));
        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    [Fact]
    public async Task A_step_that_needs_what_a_confirmed_step_did_not_save_fails_and_says_so()
    {
        await using var bench = await HeldAtFirstStepAsync(workflow: true, rcsi: true);
        await DecideAsync(bench, new HeldStepDecision("one", 1, StepDecisionNames.Done, "Seen in the bank."));
        var worker = bench.Worker("B", async (step, stop) => await step.Context.ReadStepDataAsync<Batch>("one", stop));

        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("failed");
        state.Failure.Should().Contain("Nothing saved by step 'one' was found");
    }

    private sealed record Batch(string Name, int SavedByAttempt);

    private static string Kind(bool workflow) => workflow ? "Workflow" : "Operation";

    private static async Task<Bench> HeldAtFirstStepAsync(bool workflow, bool rcsi)
    {
        var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.SafeToRepeat = false;
        await bench.SeedAsync();
        await InterruptAsync(bench, bench.FirstStep);
        await ContinueAsync(bench, []);
        (await bench.ReadAsync()).Statuses.Should().AllBe("held");
        return bench;
    }

    /// <summary>A worker takes the run and is stopped in the middle of the named step.</summary>
    private static async Task InterruptAsync(Bench bench, string stepName, Func<Step, Task>? before = null, Action<Step>? others = null)
    {
        using var stopping = new CancellationTokenSource();
        var worker = bench.Worker("stopped", async (step, stop) =>
        {
            if (step.Name != stepName)
            {
                others?.Invoke(step);
                return;
            }

            if (before is not null)
                await before(step);
            await stopping.CancelAsync();
            await Task.Delay(Timeout.Infinite, stop);
        });
        (await worker.TryClaimAsync()).Should().BeTrue();
        (await Record.ExceptionAsync(() => worker.ProcessAsync(stopping.Token))).Should().BeAssignableTo<OperationCanceledException>();
    }

    private static async Task ContinueAsync(Bench bench, List<string> calls)
    {
        var worker = bench.Worker("B", (step, _) =>
        {
            calls.Add(step.Name);
            return Task.CompletedTask;
        });
        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();
    }

    /// <summary>
    /// A worker holds the run, and <paramref name="other"/> starts when the hold is written but not committed. Returns what the other one threw.
    /// </summary>
    private static async Task<Exception?> HoldWhileAsync(Bench bench, Func<Task> other)
    {
        Task<Exception?>? result = null;
        var commit = new BeforeCommit(async () =>
        {
            result = Task.Run(() => Record.ExceptionAsync(other));
            await Task.WhenAny(result, Task.Delay(TimeSpan.FromSeconds(2)));
        });
        BeforeSaving saving = null!;
        saving = new BeforeSaving(db =>
        {
            commit.Armed = db.ChangeTracker.Entries<OperationRunEntity>().Any(x => x.Entity.Status == WorkflowLifecycleStatusNames.Held);
            saving.Armed = !commit.Armed;
            return Task.CompletedTask;
        }) { Armed = true };
        var worker = bench.Worker("B", (_, _) => Task.CompletedTask, saving, commit);
        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();
        commit.Fired.Should().Be(1);
        return await result!;
    }

    private static async Task<string> DecideAsync(Bench bench, HeldStepDecision decision)
    {
        var user = NewUserId();
        await bench.Scratch.AddUserAsync(user, NewUsername("decider"));
        await using var db = bench.Scratch.NewDb();
        var decided = await new HeldRunService(db, new Rights(allowed: true), new Rights(allowed: true), NewUnit(db, new Principal(user)))
            .DecideAsync(new OperationRunId(Run), decision);
        decided.Should().NotBeNull();
        return user;
    }

    private static async Task ParkAsync(Bench bench, params IInterceptor[] interceptors)
    {
        var user = NewUserId();
        await bench.Scratch.AddUserAsync(user, NewUsername("parker"));
        await using var db = bench.Scratch.NewDb(interceptors);
        await new WorkflowExternalControlService(db, new Rights(allowed: true), NewUnit(db, new Principal(user))).RequestParkAsync(new OperationRunId(Run));
    }

    private static async Task CancelAsync(Bench bench, bool workflow, params IInterceptor[] interceptors)
    {
        var user = NewUserId();
        await bench.Scratch.AddUserAsync(user, NewUsername("canceller"));
        await using var db = bench.Scratch.NewDb(interceptors);
        var unit = NewUnit(db, new Principal(user));
        (workflow
            ? await new WorkflowCancelService(db, new Rights(allowed: true), unit).RequestCancelAsync(new OperationRunId(Run))
            : await new OperationCancelService(db, new Rights(allowed: true), unit).RequestCancelAsync(new OperationRunId(Run))).Should().BeTrue();
    }

    private static async Task ShouldBeCancelledAsync(Bench bench)
    {
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("cancelled");
        state.Lifecycle.TakeLast(2).Should().BeEquivalentTo("cancel_requested", "cancelled");
        (await bench.Worker("C", (_, _) => Task.CompletedTask).TryClaimAsync()).Should().BeFalse();
        (await bench.Scratch.ScalarAsync<int>($"SELECT COUNT(*) FROM AuditLogs WHERE TargetId = N'{Run}'")).Should().Be(1);
    }

    private static async Task<string?> HoldReasonAsync(Bench bench)
    {
        await using var db = bench.Scratch.NewDb();
        return await db.OperationRuns.Where(x => x.Id == Run).Select(x => x.HoldReason).SingleAsync();
    }

    private sealed class Rights(bool allowed) : IWorkflowExternalControlAuthorizationService, IOperationRunCancelAuthorizationService, IWorkflowRunCancelAuthorizationService
    {
        public ValueTask EnsureCanControlRunAsync(WorkflowDefinitionId workflowDefinitionId, CancellationToken cancellationToken = default) => Check();

        public ValueTask EnsureCanCancelRunAsync(OperationId operationId, CancellationToken cancellationToken = default) => Check();

        public ValueTask EnsureCanCancelRunAsync(WorkflowDefinitionId workflowDefinitionId, CancellationToken cancellationToken = default) => Check();

        private ValueTask Check() => allowed ? ValueTask.CompletedTask : throw new UnauthorizedAccessException();
    }
}
