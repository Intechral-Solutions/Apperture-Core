using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Reflection;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.Integration;
using Apperture.Core.Application.OperationItems;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Workflow;
using Apperture.IntegrationTests.Audit;
using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Migrations;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimeHost.Windows.WorkerHost;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Engine;
using Apperture.RuntimePlane.Engine.Claims;
using Apperture.Shared.Kernel;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Apperture.IntegrationTests;

/// <summary>
/// A run belongs to one claim at a time, and every change to it is saved on its own. Each rule is shown for workflows and operations, with row
/// versioning off and on, because a reader waits for a writer in only one of the two.
/// </summary>
[Collection(SqlServerIntegrationCollection.Name)]
public sealed partial class StartRequestClaimSqlServerTests
{
    private const string Run = "run-1";
    private const string EventType = "test.step.did_something";

    public static TheoryData<bool, bool> Cases => new() { { true, false }, { true, true }, { false, false }, { false, true } };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_displaced_worker_saves_nothing_when_its_step_returns(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var other = bench.Worker("B", (_, _) => Task.CompletedTask);
        Exception? itemRefused = null;
        var displaced = bench.Worker("A", async (step, _) =>
        {
            var group = await step.BeginGroupAsync();
            await step.AddItemAsync(group, 1);
            await step.EmitAsync(PlatformEventSeverities.Info);
            await bench.ExpireClaimAsync();
            (await other.TryClaimAsync()).Should().BeTrue();
            itemRefused = await Record.ExceptionAsync(() => step.AddItemAsync(group, 2));
        });

        (await displaced.TryClaimAsync()).Should().BeTrue();
        await displaced.ProcessAsync();

        itemRefused.Should().BeOfType<StartClaimLostException>();
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("running");
        state.Steps.Should().Equal($"{bench.FirstStep}:running:{bench.FirstAttempt}");
        state.Events.Should().BeEmpty();
        state.Items.Should().Be(1, "the item saved while the claim held stays, the later one does not");
        state.ClaimedBy.Should().Be("B");

        await other.ProcessAsync();

        state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Lifecycle.Should().Equal("started", "recovered", "completed");
        state.Groups.Should().Equal("Failed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_displaced_worker_saves_nothing_when_its_step_throws(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var other = bench.Worker("B", (_, _) => Task.CompletedTask);
        var displaced = bench.Worker("A", async (step, _) =>
        {
            await step.EmitAsync(PlatformEventSeverities.Error);
            await bench.ExpireClaimAsync();
            (await other.TryClaimAsync()).Should().BeTrue();
            throw new InvalidOperationException("late");
        });

        (await displaced.TryClaimAsync()).Should().BeTrue();
        await displaced.ProcessAsync();

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("running");
        state.Events.Should().BeEmpty();
        state.Failure.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_step_is_told_to_stop_when_its_claim_is_taken(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var other = bench.Worker("B", (_, _) => Task.CompletedTask);
        var displaced = bench.Worker("A", async (_, stop) =>
        {
            await bench.ExpireClaimAsync();
            (await other.TryClaimAsync()).Should().BeTrue();
            await Task.Delay(TimeSpan.FromSeconds(30), stop);
        });

        (await displaced.TryClaimAsync()).Should().BeTrue();
        var clock = Stopwatch.StartNew();
        await displaced.ProcessAsync();

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15));
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("running");
        state.Failure.Should().BeNull();
    }

    /// <summary>Two real workers poll the same queue; the step takes three times as long as a claim lasts.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_step_longer_than_the_claim_runs_once(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var calls = new ConcurrentQueue<string>();
        StepCode slowFirst = async (step, stop) =>
        {
            calls.Enqueue(step.Name);
            if (step.Name == bench.FirstStep)
                await Task.Delay(3 * Bench.Lease, stop);
        };
        await using var servicesA = bench.Services(slowFirst);
        await using var servicesB = bench.Services(slowFirst);
        using var a = bench.HostedWorker(servicesA);
        using var b = bench.HostedWorker(servicesB);

        await a.StartAsync(default);
        await b.StartAsync(default);
        await bench.WaitForAsync(x => x.Statuses.All(s => s == "completed"), TimeSpan.FromSeconds(60));
        await a.StopAsync(default);
        await b.StopAsync(default);

        calls.Should().Equal(bench.StepNames);
        (await bench.ReadAsync()).Lifecycle.Should().Equal("started", "completed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_polling_worker_picks_up_a_run_whose_claim_ran_out(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        (await bench.Worker("gone", (_, _) => Task.CompletedTask).TryClaimAsync()).Should().BeTrue();
        await using var services = bench.Services((_, _) => Task.CompletedTask);
        using var worker = bench.HostedWorker(services);

        await worker.StartAsync(default);
        await bench.WaitForAsync(x => x.Statuses.All(s => s == "completed"), TimeSpan.FromSeconds(30));
        await worker.StopAsync(default);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_running_step_blocks_no_reader_and_holds_no_transaction(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        State? seen = null;
        var openTransactions = -1;
        var worker = bench.Worker("A", async (_, _) =>
        {
            seen ??= await bench.ReadAsync(commandTimeoutSeconds: 3);
            openTransactions = Math.Max(openTransactions, await bench.OpenTransactionsAsync("A"));
        });

        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();

        seen.Should().NotBeNull();
        seen!.Statuses.Should().AllBe("running");
        seen.Steps.Should().Equal($"{bench.FirstStep}:running:{bench.FirstAttempt}");
        seen.Lifecycle.Should().Equal("started");
        openTransactions.Should().Be(0);
        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    /// <summary>The worker stops in the last step. Finished steps are not repeated and the interrupted one keeps both of its attempts.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Another_worker_continues_at_the_interrupted_step(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        using var stopping = new CancellationTokenSource();
        var calls = new ConcurrentQueue<string>();
        var stopped = bench.Worker("A", async (step, stop) =>
        {
            calls.Enqueue("A:" + step.Name);
            await step.EmitAsync(PlatformEventSeverities.Info);
            if (step.Name != bench.StepNames[^1])
                return;
            await stopping.CancelAsync();
            await Task.Delay(Timeout.Infinite, stop);
        });
        (await stopped.TryClaimAsync()).Should().BeTrue();

        (await Record.ExceptionAsync(() => stopped.ProcessAsync(stopping.Token))).Should().BeAssignableTo<OperationCanceledException>();

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("running", "a step that was interrupted did not fail");
        state.Events.Should().HaveCount(bench.StepNames.Length - 1);
        var next = bench.Worker("B", (step, _) =>
        {
            calls.Enqueue("B:" + step.Name);
            return Task.CompletedTask;
        });
        (await next.TryClaimAsync()).Should().BeTrue("a worker that stops hands its run over");
        await next.ProcessAsync();

        calls.Should().Equal([.. bench.StepNames.Select(x => "A:" + x), "B:" + bench.StepNames[^1]]);
        state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        string[] earlier = workflow ? ["one:completed:1"] : [];
        state.Steps.Should().Equal([.. earlier,
            $"{bench.StepNames[^1]}:interrupted:{bench.FirstAttempt}", $"{bench.StepNames[^1]}:completed:{bench.FirstAttempt + 1}"]);
        state.Lifecycle.Should().Equal("started", "recovered", "completed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Connections_lost_during_a_step_do_not_repeat_it(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            await step.EmitAsync(PlatformEventSeverities.Info);
            await bench.KillSessionsAsync("A");
        });

        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();

        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Events.Should().HaveCount(bench.StepNames.Length);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_database_that_stays_away_leaves_the_run_for_the_next_claim(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var outage = new Outage();
        var calls = 0;
        var worker = bench.Worker("A", (_, _) =>
        {
            calls++;
            outage.Active = true;
            return Task.CompletedTask;
        }, outage);
        (await worker.TryClaimAsync()).Should().BeTrue();

        (await Record.ExceptionAsync(() => worker.ProcessAsync())).Should().BeOfType<RetryLimitExceededException>();

        calls.Should().Be(1);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("running");
        state.Steps.Should().Equal($"{bench.FirstStep}:running:{bench.FirstAttempt}");

        await bench.ExpireClaimAsync();
        var next = bench.Worker("B", (_, _) => Task.CompletedTask);
        (await next.TryClaimAsync()).Should().BeTrue();
        await next.ProcessAsync();
        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    /// <summary>Every commit reaches the server, but its answer is lost once. Nothing may be saved twice, and no step may run twice.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_lost_commit_answer_changes_nothing(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var lost = new LostCommitAnswers(new TimeoutException("The answer to the commit was lost."));
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            await step.EmitAsync(PlatformEventSeverities.Info);
            await step.AddItemAsync(await step.BeginGroupAsync(), 1);
        }, lost);

        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();

        lost.Count.Should().BeGreaterThan(2);
        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Steps.Should().Equal(bench.StepNames.Select(x => $"{x}:completed:{bench.FirstAttempt}"));
        state.Lifecycle.Should().Equal("started", "completed");
        state.Events.Should().HaveCount(bench.StepNames.Length);
        state.Groups.Should().HaveCount(bench.StepNames.Length);
        state.Items.Should().Be(bench.StepNames.Length);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_result_the_database_refuses_fails_the_run_without_repeating_the_step(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            await step.EmitAsync(PlatformEventSeverities.Info, id: "same");
            await step.EmitAsync(PlatformEventSeverities.Info, id: "same");
        });

        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();

        calls.Should().Be(1);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("failed");
        state.Events.Should().BeEmpty();
        state.Failure.Should().Contain("finished, but its result could not be saved");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_failed_step_announces_no_success(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var duringStep = -1;
        var worker = bench.Worker("A", async (step, _) =>
        {
            await step.EmitAsync(PlatformEventSeverities.Info);
            await step.EmitAsync(PlatformEventSeverities.Warning);
            duringStep = (await bench.ReadAsync()).Events.Count;
            throw new InvalidOperationException("broken");
        });

        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();

        duringStep.Should().Be(0);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("failed");
        state.Steps.Should().Equal($"{bench.FirstStep}:failed:{bench.FirstAttempt}");
        state.Events.Should().Equal(PlatformEventSeverities.Warning);
        state.ClaimedBy.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_second_claim_by_the_same_worker_ends_the_first(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var firstCalls = 0;
        var first = bench.Worker("A", (_, _) =>
        {
            firstCalls++;
            return Task.CompletedTask;
        });
        var second = bench.Worker("A", (_, _) => Task.CompletedTask);
        (await first.TryClaimAsync()).Should().BeTrue();
        await bench.ExpireClaimAsync();
        (await second.TryClaimAsync()).Should().BeTrue();

        await first.ProcessAsync();

        firstCalls.Should().Be(0);
        (await bench.ReadAsync()).Lifecycle.Should().BeEmpty();
        await second.ProcessAsync();
        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_cancel_during_a_step_ends_the_run_after_it(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var worker = bench.Worker("A", (_, _) => bench.RequestCancelAsync());

        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("cancelled");
        state.Steps.Should().Equal($"{bench.FirstStep}:completed:{bench.FirstAttempt}");
        state.Lifecycle.Should().Equal("started", "cancelled");
        state.ClaimedBy.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_parked_workflow_waits_for_resume_and_continues(bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow: true, rcsi);
        await bench.SeedAsync();
        var calls = new List<string>();
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls.Add(step.Name);
            if (step.Name == "one")
                await bench.RequestControlAsync(WorkflowExternalControlKindNames.Park);
        });
        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("parked");
        state.ClaimedBy.Should().BeNull();
        (await worker.TryClaimAsync()).Should().BeFalse();

        await bench.RequestControlAsync(WorkflowExternalControlKindNames.Resume);
        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync();

        calls.Should().Equal("one", "two");
        state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Lifecycle.Should().Equal("started", "parked", "resumed", "completed");
    }

    /// <summary>
    /// The queue of an installation before the upgrade: one request waits, one was running when the workers were stopped, one is parked and one
    /// is finished. The previous release committed the claim first and everything else at the end, so its running request has no steps.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_upgrade_keeps_every_request_usable(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi, Iam102b_MfaReplacementCandidates.MigrationId);
        await bench.SeedBeforeUpgradeAsync("waiting", "requested", "requested", claimed: false);
        await bench.SeedBeforeUpgradeAsync("running", "running", "requested", claimed: true);
        await bench.SeedBeforeUpgradeAsync("finished", "completed", "completed", claimed: false);
        if (workflow)
            await bench.SeedBeforeUpgradeAsync("parked", "parked", "parked", claimed: false);

        await bench.Scratch.MigrateToCurrentAsync();

        var worker = bench.Worker("B", (_, _) => Task.CompletedTask);
        foreach (var run in new[] { "waiting", "running" })
        {
            (await worker.TryClaimAsync(run)).Should().BeTrue();
            await worker.ProcessAsync(run: run);
            var state = await bench.ReadAsync(run: run);
            state.Statuses.Should().AllBe("completed");
            state.Lifecycle.Should().Equal("started", "completed");
        }

        (await worker.TryClaimAsync("finished")).Should().BeFalse();
        if (workflow)
        {
            (await worker.TryClaimAsync("parked")).Should().BeFalse();
            await bench.RequestControlAsync(WorkflowExternalControlKindNames.Resume, "parked");
            (await worker.TryClaimAsync("parked")).Should().BeTrue();
            await worker.ProcessAsync(run: "parked");
            (await bench.ReadAsync(run: "parked")).Statuses.Should().AllBe("completed");
        }

        // Down and up again: the columns go and come back, the requests stay.
        await bench.Scratch.MigrateToAsync(Iam102b_MfaReplacementCandidates.MigrationId);
        await bench.Scratch.MigrateToCurrentAsync();
        (await bench.ReadAsync(run: "finished")).Statuses.Should().AllBe("completed");
    }

    /// <summary>
    /// The previous release always numbers its attempt as the first. So going back removes the attempts of the step an unfinished run is at, and
    /// keeps every step that is done.
    /// </summary>
    [Fact]
    public async Task Going_back_frees_only_the_step_an_unfinished_run_is_at()
    {
        await using var bench = await Bench.CreateAsync(workflow: true, rcsi: true);
        foreach (var status in new[] { "parked", "running", "completed" })
        {
            await bench.SeedBeforeUpgradeAsync(status, status, status, claimed: false);
            await bench.Scratch.ExecuteAsync($"""
                UPDATE WorkflowInstances SET CurrentStepName = N'two' WHERE Id = N'i-{status}';
                INSERT INTO WorkflowStepInstances (WorkflowInstanceId, StepName, Attempt, Status, StartedAt)
                VALUES (N'i-{status}', N'one', 1, N'completed', SYSDATETIMEOFFSET()), (N'i-{status}', N'two', 1, N'interrupted', SYSDATETIMEOFFSET());
                """);
        }

        await bench.Scratch.MigrateToAsync(Iam102b_MfaReplacementCandidates.MigrationId);

        async Task<int> LeftAsync(string run, string step) => await bench.Scratch.ScalarAsync<int>(
            $"SELECT COUNT(*) FROM WorkflowStepInstances WHERE WorkflowInstanceId = N'i-{run}' AND StepName = N'{step}';");
        (await LeftAsync("parked", "two")).Should().Be(0);
        (await LeftAsync("running", "two")).Should().Be(0);
        (await LeftAsync("completed", "two")).Should().Be(1);
        foreach (var run in new[] { "parked", "running", "completed" })
            (await LeftAsync(run, "one")).Should().Be(1);
    }

    /// <summary>The rule module authors are given: return when the work is done, throw when it is not. A return is never second-guessed.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_step_that_returns_after_the_stop_signal_is_done(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        using var stopping = new CancellationTokenSource();
        var worker = bench.Worker("A", async (step, _) =>
        {
            await step.EmitAsync(PlatformEventSeverities.Info);
            if (step.Name == bench.StepNames[^1])
                await stopping.CancelAsync();
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync(stopping.Token);

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Events.Should().HaveCount(bench.StepNames.Length);
    }

    /// <summary>A handler that catches everything turns the cancellation itself into a failure of its own.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_failure_declared_after_the_stop_signal_is_an_interruption(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        using var stopping = new CancellationTokenSource();
        var worker = bench.Worker("A", async (_, stop) =>
        {
            await stopping.CancelAsync();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stop);
            }
            catch (Exception ex)
            {
                throw OperatorExecutionResult.FailInline("Query failed: " + ex.Message, new { code = "x" });
            }
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        (await Record.ExceptionAsync(() => worker.ProcessAsync(stopping.Token))).Should().BeAssignableTo<OperationCanceledException>();

        (await bench.ReadAsync()).Statuses.Should().AllBe("running");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task An_outage_that_endangers_the_claim_interrupts_the_step(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var outage = new Outage();
        var worker = bench.Worker("A", async (_, stop) =>
        {
            outage.Active = true;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stop);
            }
            finally
            {
                outage.Active = false;
            }
        }, outage);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("running");
        state.Steps.Should().Equal($"{bench.FirstStep}:running:{bench.FirstAttempt}");
    }

    /// <summary>A real client time-out, which the retry strategy by itself does not count as temporary.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_commit_answer_lost_to_a_time_out_keeps_the_outcome(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var lost = new LostCommitAnswers(await bench.TimeOutAsync());
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            await step.EmitAsync(PlatformEventSeverities.Info);
        }, lost);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        lost.Count.Should().BeGreaterThan(2);
        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Steps.Should().Equal(bench.StepNames.Select(x => $"{x}:completed:{bench.FirstAttempt}"));
        state.Events.Should().HaveCount(bench.StepNames.Length);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_session_lost_inside_a_save_is_no_refusal(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var fault = new BeforeCommit(() => bench.KillSessionsAsync("A"));
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            await step.EmitAsync(PlatformEventSeverities.Info);
            fault.Armed = true;
        }, fault);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        fault.Fired.Should().Be(bench.StepNames.Length);
        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Events.Should().HaveCount(bench.StepNames.Length);
        state.Lifecycle.Should().Equal("started", "completed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_session_lost_before_a_save_is_written_is_no_refusal(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var fault = new BeforeSaving(_ => bench.KillSessionsAsync("A"));
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            await step.EmitAsync(PlatformEventSeverities.Info);
            fault.Armed = true;
        }, fault);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        fault.Fired.Should().Be(bench.StepNames.Length);
        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Events.Should().HaveCount(bench.StepNames.Length);
        state.Lifecycle.Should().Equal("started", "completed");
    }

    /// <summary>The client then reports its own state, without any error from the server, and ending the transaction can fail as well.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_connection_closed_under_a_save_is_no_refusal(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var fault = new BeforeSaving(db => db.Database.GetDbConnection().CloseAsync());
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            await step.EmitAsync(PlatformEventSeverities.Info);
            fault.Armed = true;
        }, fault);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        fault.Fired.Should().Be(bench.StepNames.Length);
        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Events.Should().HaveCount(bench.StepNames.Length);
        state.Lifecycle.Should().Equal("started", "completed");
    }

    /// <summary>The next statement gets a new connection, where nothing holds the claim any more.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task An_item_is_not_saved_once_its_claim_check_is_lost(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var next = bench.Worker("B", (_, _) => Task.CompletedTask);
        var fault = new AfterClaimCheck(async connection =>
        {
            await connection.CloseAsync();
            await bench.ExpireClaimAsync();
            (await next.TryClaimAsync()).Should().BeTrue();
        });
        Exception? told = null;
        var worker = bench.Worker("A", async (step, _) =>
        {
            var group = await step.BeginGroupAsync();
            fault.Armed = true;
            told = await Record.ExceptionAsync(() => step.AddItemAsync(group, 1));
        }, fault);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        fault.Fired.Should().Be(1);
        told.Should().BeOfType<StartClaimLostException>();
        var state = await bench.ReadAsync();
        state.Items.Should().Be(0);
        state.ClaimedBy.Should().Be("B");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_commit_that_never_arrived_is_made_again(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var fault = new BeforeCommit(() => throw new TimeoutException("Never sent."));
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            await step.EmitAsync(PlatformEventSeverities.Info);
            fault.Armed = true;
        }, fault);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        fault.Fired.Should().Be(bench.StepNames.Length);
        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Events.Should().HaveCount(bench.StepNames.Length);
        state.Lifecycle.Should().Equal("started", "completed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_session_lost_while_a_failure_is_saved_does_not_repeat_the_step(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var fault = new BeforeCommit(() => bench.KillSessionsAsync("A"));
        var worker = bench.Worker("A", (_, _) =>
        {
            fault.Armed = true;
            throw new InvalidOperationException("broken");
        }, fault);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        fault.Fired.Should().Be(1);
        (await bench.ReadAsync()).Statuses.Should().AllBe("failed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_failure_is_saved_without_its_events_when_the_database_refuses_them(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var worker = bench.Worker("A", async (step, _) =>
        {
            await step.EmitAsync(PlatformEventSeverities.Warning, id: "same");
            await step.EmitAsync(PlatformEventSeverities.Warning, id: "same");
            throw new InvalidOperationException("broken");
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("failed");
        state.Failure.Should().Contain("broken");
        state.Events.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task An_event_with_a_known_dedupe_key_is_saved_once(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        await using (var db = bench.Scratch.NewDb())
            await new SqlPlatformEventStore(db).AppendAsync(Step.Event(PlatformEventSeverities.Info, null, null, "known"));
        var worker = bench.Worker("A", async (step, _) =>
        {
            await step.EmitAsync(PlatformEventSeverities.Info, dedupeKey: "known");
            await step.EmitAsync(PlatformEventSeverities.Info, dedupeKey: "new");
            await step.EmitAsync(PlatformEventSeverities.Info, dedupeKey: "new");
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Events.Should().HaveCount(2);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_cancel_during_the_last_step_is_preferred_over_completed(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var worker = bench.Worker("A", (step, _) => step.Name == bench.StepNames[^1] ? bench.RequestCancelAsync() : Task.CompletedTask);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync();

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("cancelled");
        state.Lifecycle.Should().Equal("started", "cancelled");
    }

    /// <summary>
    /// A retried item whose run was interrupted after saving it. The attempt that finished decides. When it saved no item, the first one counts.
    /// </summary>
    [Theory]
    [InlineData(false, "Succeeded", "Failed", "Failed")]
    [InlineData(true, "Succeeded", "Failed", "Failed")]
    [InlineData(false, "Failed", "Succeeded", "Succeeded")]
    [InlineData(true, "Failed", "Succeeded", "Succeeded")]
    [InlineData(false, "Succeeded", null, "Succeeded")]
    [InlineData(true, "Succeeded", null, "Succeeded")]
    public async Task An_item_retry_takes_the_outcome_of_the_attempt_that_finished(bool rcsi, string first, string? second, string expected)
    {
        await using var bench = await Bench.CreateAsync(workflow: false, rcsi);
        await bench.SeedAsync();
        string attemptId;
        await using (var db = bench.Scratch.NewDb())
        {
            db.OperationRuns.Add(new OperationRunEntity { Id = "parent", WorkflowInstanceId = "i-parent", DefinitionId = "Test.Act", Status = "completed", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            var items = new SqlOperationItemStore(db);
            var group = await items.BeginGroupAsync(new BeginOperationGroupRequest("parent", "Test", null, null, "test"));
            var item = await items.AppendItemAsync(new AppendOperationItemRequest(group.OperationGroupId, "parent", 1, "Failed", IsRetryable: true));
            attemptId = (await new SqlOperationItemRetryAttemptStore(db).CreateAsync(new CreateOperationItemRetryAttemptRequest(
                item.OperationItemId, "parent", group.OperationGroupId, 1, "key", null, null, OperationItemRetryAttemptStatuses.Dispatched, ChildRunId: Run))).OperationItemRetryAttemptId;
        }

        async Task SaveItemAsync(Step step, string status) =>
            await step.AddItemAsync(await step.BeginGroupAsync(), 1, status, $$"""{"retryAttemptId":"{{attemptId}}"}""");
        using var stopping = new CancellationTokenSource();
        var a = bench.Worker("A", async (step, stop) =>
        {
            await SaveItemAsync(step, first);
            await stopping.CancelAsync();
            await Task.Delay(Timeout.Infinite, stop);
        });
        (await a.TryClaimAsync()).Should().BeTrue();
        await Record.ExceptionAsync(() => a.ProcessAsync(stopping.Token));
        await bench.ExpireClaimAsync();
        var b = bench.Worker("B", (step, _) => second is null ? Task.CompletedTask : SaveItemAsync(step, second));
        (await b.TryClaimAsync()).Should().BeTrue();
        await b.ProcessAsync();

        await using var read = bench.Scratch.NewDb();
        var result = await new OperationItemRetryReconciliationService(read, new SqlOperationItemStore(read), new SqlOperationItemRetryAttemptStore(read))
            .ReconcileByChildRunAsync(Run);

        result!.Status.Should().Be(expected);
    }

    /// <summary>
    /// The earlier release always inserts the first attempt of the step a run is at. After a rollback that number must be free, and finished
    /// steps must still be there.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_rollback_frees_the_attempt_of_an_interrupted_step(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        using var stopping = new CancellationTokenSource();
        var worker = bench.Worker("A", async (step, stop) =>
        {
            if (step.Name != bench.StepNames[^1])
                return;
            await stopping.CancelAsync();
            await Task.Delay(Timeout.Infinite, stop);
        });
        (await worker.TryClaimAsync()).Should().BeTrue();
        await Record.ExceptionAsync(() => worker.ProcessAsync(stopping.Token));

        await bench.Scratch.MigrateToAsync(Iam102b_MfaReplacementCandidates.MigrationId);

        var kind = workflow ? "Workflow" : "Operation";
        var steps = await bench.Scratch.RowsAsync($"SELECT StepName FROM {kind}StepInstances");
        steps.Select(x => x["StepName"]).Should().Equal(bench.StepNames[..^1]);
        (await bench.Scratch.ScalarAsync<string>($"SELECT CurrentStepName FROM {kind}Instances")).Should().Be(bench.StepNames[^1]);

        await bench.Scratch.MigrateToCurrentAsync();
        var next = bench.Worker("B", (_, _) => Task.CompletedTask);
        (await next.TryClaimAsync()).Should().BeTrue();
        await next.ProcessAsync();
        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    private delegate Task StepCode(Step step, CancellationToken stop);

    private sealed record State(
        IReadOnlyList<string> Statuses, IReadOnlyList<string> Steps, IReadOnlyList<string> Lifecycle, IReadOnlyList<string> Events,
        IReadOnlyList<string> Groups, int Items, string? ClaimedBy, string? Failure);

    /// <summary>What a module handler can reach: its own service scope.</summary>
    private sealed class Step(string name, string run, IPlatformEventStore events, IOperationItemStore items, IStepExecutionContext context)
    {
        public string Name => name;

        public IStepExecutionContext Context => context;

        public async Task EmitAsync(string severity, string? id = null, string? dedupeKey = null) =>
            await events.AppendAsync(Event(severity, id, run, dedupeKey));

        public static PlatformEventEnvelope Event(string severity, string? id, string? run, string? dedupeKey)
        {
            var now = DateTimeOffset.UtcNow;
            return new PlatformEventEnvelope(
                id is null ? PlatformEventId.New() : new PlatformEventId(id), EventType, "test", "1.0", "application/json", "{}", now, now, severity,
                null, dedupeKey, null, null, null, run, null, null, null, null);
        }

        public async Task<string> BeginGroupAsync() =>
            (await items.BeginGroupAsync(new BeginOperationGroupRequest(run, "Test", null, null, "test"))).OperationGroupId;

        public Task AddItemAsync(string group, int sequence, string status = OperationItemStatuses.Succeeded, string? metadata = null) =>
            items.AppendItemAsync(new AppendOperationItemRequest(group, run, sequence, status, MetadataJson: metadata));
    }

    private sealed class StepExecutor(StepCode code, IPlatformEventStore events, IOperationItemStore items) : IWorkflowExecutor
    {
        public async ValueTask<object?> ExecuteStepAsync(
            WorkflowDefinition definition, string stepName, WorkflowInstance instance, IReadOnlyDictionary<string, object?>? parameters,
            string? integrationId, WorkflowStepExecutionScope? executionScope, CancellationToken cancellationToken)
        {
            var context = new StepExecutionContext(Unused<IRuntimeSlotResolver>.Create(), definition.ModuleId, integrationId, executionScope);
            await code(new Step(stepName, executionScope!.RunId!, events, items, context), cancellationToken);
            return null;
        }
    }

    private sealed class WorkerUnderTest(
        Func<string, CancellationToken, Task<bool>> claim, Func<string, CancellationToken, Task> process)
    {
        public Task<bool> TryClaimAsync(string run = Run) => claim(run, default);

        public Task ProcessAsync(CancellationToken stopping = default, string run = Run) => process(run, stopping);
    }

    private sealed class Bench : IAsyncDisposable
    {
        public static readonly TimeSpan Lease = TimeSpan.FromSeconds(4);
        private static readonly TimeSpan Renew = TimeSpan.FromSeconds(1);

        private readonly bool _workflow;
        private readonly List<IAsyncDisposable> _owned = [];

        private Bench(bool workflow, AuditSqlScratch scratch)
        {
            _workflow = workflow;
            Scratch = scratch;
        }

        public AuditSqlScratch Scratch { get; }

        /// <summary>A stopping worker tells its step to stop at once, unless a test sets something else.</summary>
        public StepExecutionOptions Steps { get; set; } = new()
        {
            ShutdownWait = TimeSpan.Zero, StopGrace = TimeSpan.FromSeconds(5), CancelCheckInterval = TimeSpan.FromMilliseconds(200)
        };

        /// <summary>What the module sets in code, for every step.</summary>
        public TimeSpan? TimeLimit { get; set; }

        /// <summary>What the module says about every step: it may run again after it was interrupted.</summary>
        public bool SafeToRepeat { get; set; } = true;

        /// <summary>How often the module lets every step repeat. Null for the platform's default.</summary>
        public int? RepeatLimit { get; set; }

        /// <summary>What the module calls the operation, and so its one step.</summary>
        public string OperationName { get; set; } = "Act";

        private Definitions Module => new(TimeLimit, SafeToRepeat, RepeatLimit, OperationName);

        /// <summary>The integration the seeded run belongs to.</summary>
        public string? Integration { get; set; }

        /// <summary>Saves a time limit of an integration as it is stored, for the first step or the operation.</summary>
        public async Task SaveTimeLimitAsync(string integration, string valueJson)
        {
            await using var db = Scratch.NewDb();
            await new SqlPlatformSettingValueRepository(db).UpsertAsync(
                new PlatformSettingValue
                {
                    Key = _workflow ? StepTimeLimitSettings.KeyOfStep("Test.Flow", "one") : StepTimeLimitSettings.KeyOfOperation("Test.Act"),
                    ScopeKind = PlatformSettingScopeConstants.IntegrationKind,
                    ScopeId = integration,
                    ValueJson = valueJson
                },
                expectedRowVersion: null);
        }

        /// <summary>A workflow of two steps, or the one step an operation has.</summary>
        public string[] StepNames => _workflow ? ["one", "two"] : [OperationName];

        public string FirstStep => StepNames[0];

        public int FirstAttempt => _workflow ? 1 : 0;

        public static async Task<Bench> CreateAsync(bool workflow, bool rcsi, string? migration = null) =>
            new(workflow, migration is null
                ? await AuditIsolation.CreateAsync("Apperture_Claim", rcsi)
                : await AuditIsolation.CreateAtMigrationAsync("Apperture_Claim", rcsi, migration));

        public async Task SeedAsync()
        {
            await using var db = Scratch.NewDb();
            AddRun(db, Run, "requested");
            var now = DateTimeOffset.UtcNow;
            if (_workflow)
                db.WorkflowStartRequests.Add(new WorkflowStartRequestEntity { RunId = Run, WorkflowInstanceId = "i-" + Run, WorkflowDefinitionId = "Test.Flow", IntegrationId = Integration, CreatedAt = now, Status = "requested" });
            else
                db.OperationStartRequests.Add(new OperationStartRequestEntity { RunId = Run, OperationInstanceId = "i-" + Run, OperationDefinitionId = "Test.Act", IntegrationId = Integration, CreatedAt = now, Status = "requested" });
            await db.SaveChangesAsync();
        }

        /// <summary>The run and its start request go in as SQL: the entities already have columns that this schema does not.</summary>
        public async Task SeedBeforeUpgradeAsync(string run, string requestStatus, string runStatus, bool claimed)
        {
            await using (var db = Scratch.NewDb())
            {
                AddInstance(db, run, runStatus);
                await db.SaveChangesAsync();
            }

            var (table, kind, definition) = _workflow
                ? ("WorkflowStartRequests", "Workflow", "Test.Flow")
                : ("OperationStartRequests", "Operation", "Test.Act");
            await Scratch.ExecuteAsync($"""
                INSERT INTO OperationRuns (Id, WorkflowInstanceId, DefinitionId, Status, CreatedAt)
                VALUES (N'{run}', N'i-{run}', N'{definition}', N'{runStatus}', SYSDATETIMEOFFSET());
                INSERT INTO {table} (RunId, {kind}InstanceId, {kind}DefinitionId, CreatedAt, Status, ClaimedAt, ClaimedBy)
                VALUES (N'{run}', N'i-{run}', N'{definition}', SYSDATETIMEOFFSET(), N'{requestStatus}',
                        {(claimed ? "SYSDATETIMEOFFSET()" : "NULL")}, {(claimed ? "N'old-worker'" : "NULL")});
                """);
        }

        private void AddRun(AppertureDbContext db, string run, string status)
        {
            AddInstance(db, run, status);
            db.OperationRuns.Add(new OperationRunEntity
            {
                Id = run, WorkflowInstanceId = "i-" + run, DefinitionId = _workflow ? "Test.Flow" : "Test.Act", Status = status, CreatedAt = DateTimeOffset.UtcNow
            });
        }

        private void AddInstance(AppertureDbContext db, string run, string status)
        {
            var now = DateTimeOffset.UtcNow;
            var definition = _workflow ? "Test.Flow" : "Test.Act";
            var step = status == "parked" ? "two" : null;
            if (_workflow)
                db.WorkflowInstances.Add(new WorkflowInstanceEntity { Id = "i-" + run, DefinitionId = definition, Status = status, CurrentStepName = step, CreatedAt = now, UpdatedAt = now });
            else
                db.OperationInstances.Add(new OperationInstanceEntity { Id = "i-" + run, DefinitionId = definition, Status = status, CreatedAt = now, UpdatedAt = now });
        }

        public ServiceProvider Services(StepCode code, string name = "worker", params IInterceptor[] interceptors)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<AppertureDbContext>(o => o
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                .UseSqlServer(As(name), sql => sql.EnableRetryOnFailure(2, TimeSpan.FromMilliseconds(200), null))
                .AddInterceptors(interceptors));
            services.AddClaimedStepExecution();
            services.AddSingleton(code);
            services.AddScoped<IWorkflowExecutor, StepExecutor>();
            services.AddSingleton<IWorkflowDefinitionResolver>(Module);
            services.AddSingleton<IOperationRegistryService>(Module);
            services.AddSingleton<IIntegrationSettingDefinitionRegistry>(new CompositeIntegrationSettingDefinitionRegistry(
                new IntegrationSettingDefinitionRegistry(), new IntegrationConfigurationRegistry([]), [Module]));
            services.AddScoped<IPlatformSettingValueRepository, SqlPlatformSettingValueRepository>();
            services.AddScoped<IIntegrationSettingsResolver, IntegrationSettingsResolver>();
            services.AddSingleton(Unused<IModuleRegistryService>.Create());
            services.AddSingleton(Unused<IProcedureRegistryService>.Create());
            return services.BuildServiceProvider(validateScopes: true);
        }

        public StartRequestWorker HostedWorker(IServiceProvider services, IHostApplicationLifetime? lifetime = null) =>
            new(services.GetRequiredService<IServiceScopeFactory>(),
                services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<StartRequestWorker>>(),
                Options.Create(new WorkflowStartRequestLeaseOptions { LeaseDuration = Lease, RenewInterval = Renew }),
                Options.Create(new OperationStartRequestLeaseOptions { LeaseDuration = Lease, RenewInterval = Renew }),
                Options.Create(Steps),
                Options.Create(new RuntimeHostIdentityOptions()),
                lifetime ?? Unused<IHostApplicationLifetime>.Create());

        public WorkerUnderTest Worker(string name, StepCode code, params IInterceptor[] interceptors)
        {
            var services = Services(code, name, interceptors);
            var scope = services.CreateAsyncScope();
            _owned.Add(scope);
            _owned.Add(services);
            var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();
            var executor = new ScopedStepExecutor(services.GetRequiredService<IServiceScopeFactory>());
            var definitions = Module;
            var settings = scope.ServiceProvider.GetRequiredService<IIntegrationSettingsResolver>();
            if (_workflow)
            {
                var p = new WorkflowStartRequestProcessor(
                    db, executor, definitions, name, Options.Create(new WorkflowStartRequestLeaseOptions { LeaseDuration = Lease, RenewInterval = Renew }), procedures: null, stepExecution: Options.Create(Steps), settings: settings);
                return new WorkerUnderTest(p.TryClaimAsync, p.ProcessClaimedAsync);
            }

            var o = new OperationStartRequestProcessor(
                db, executor, definitions, name, Options.Create(new OperationStartRequestLeaseOptions { LeaseDuration = Lease, RenewInterval = Renew }), procedures: null, stepExecution: Options.Create(Steps), settings: settings);
            return new WorkerUnderTest(o.TryClaimAsync, o.ProcessClaimedAsync);
        }

        private string As(string application) =>
            new SqlConnectionStringBuilder(Scratch.ConnectionString) { ApplicationName = $"{Scratch.Catalog}-{application}" }.ConnectionString;

        public Task ExpireClaimAsync() => Scratch.ExecuteAsync(
            $"UPDATE {(_workflow ? "WorkflowStartRequests" : "OperationStartRequests")} SET ClaimExpiresAt = DATEADD(second, -1, SYSDATETIMEOFFSET()) WHERE ClaimExpiresAt IS NOT NULL;");

        public async Task<SqlException> TimeOutAsync()
        {
            await using var connection = new SqlConnection(Scratch.ConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand("WAITFOR DELAY '00:00:05'", connection) { CommandTimeout = 1 };
            return await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        }

        /// <summary>The login exists nowhere, so SQL Server refuses it with error 18456.</summary>
        public async Task<SqlException> RefusedLoginAsync()
        {
            var settings = new SqlConnectionStringBuilder(Scratch.ConnectionString)
            {
                UserID = "nobody-" + Guid.NewGuid().ToString("N"), Password = Guid.NewGuid().ToString("N"), IntegratedSecurity = false, ConnectRetryCount = 0
            };
            await using var connection = new SqlConnection(settings.ConnectionString);
            var refused = await Assert.ThrowsAsync<SqlException>(() => connection.OpenAsync());
            refused.Number.Should().Be(18456);
            return refused;
        }

        public Task<int> OpenTransactionsAsync(string name) => Scratch.ScalarAsync<int>($"""
            SELECT COUNT(*) FROM sys.dm_tran_session_transactions t JOIN sys.dm_exec_sessions s ON s.session_id = t.session_id
            WHERE s.program_name = N'{Scratch.Catalog}-{name}';
            """);

        public Task KillSessionsAsync(string name) => Scratch.ExecuteAsync($"""
            DECLARE @kill nvarchar(max) = N'';
            SELECT @kill += N'KILL ' + CAST(session_id AS nvarchar(9)) + N';' FROM sys.dm_exec_sessions WHERE program_name = N'{Scratch.Catalog}-{name}';
            EXEC(@kill);
            """);

        public async Task RequestCancelAsync()
        {
            await using var db = Scratch.NewDb();
            if (_workflow)
                db.WorkflowCancelRequests.Add(new WorkflowCancelRequestEntity { RunId = Run, WorkflowInstanceId = "i-" + Run, WorkflowDefinitionId = "Test.Flow", RequestedAt = DateTimeOffset.UtcNow });
            else
                db.OperationCancelRequests.Add(new OperationCancelRequestEntity { RunId = Run, OperationInstanceId = "i-" + Run, OperationDefinitionId = "Test.Act", RequestedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        public async Task RequestControlAsync(string kind, string run = Run)
        {
            await using var db = Scratch.NewDb();
            db.WorkflowExternalControlRequests.Add(new WorkflowExternalControlRequestEntity
            {
                RunId = run, WorkflowInstanceId = "i-" + run, WorkflowDefinitionId = "Test.Flow", ControlKind = kind, RequestedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        public async Task<State> ReadAsync(int commandTimeoutSeconds = 30, string run = Run)
        {
            await using var db = Scratch.NewDb();
            db.Database.SetCommandTimeout(commandTimeoutSeconds);
            var id = "i-" + run;
            var row = await db.OperationRuns.AsNoTracking().SingleAsync(x => x.Id == run);
            string request, instance;
            string? claimedBy;
            List<string> steps, lifecycle;
            if (_workflow)
            {
                var r = await db.WorkflowStartRequests.AsNoTracking().SingleAsync(x => x.RunId == run);
                (request, claimedBy) = (r.Status, r.ClaimedBy);
                instance = (await db.WorkflowInstances.AsNoTracking().SingleAsync(x => x.Id == id)).Status;
                steps = await db.WorkflowStepInstances.AsNoTracking().Where(x => x.WorkflowInstanceId == id).OrderBy(x => x.StartedAt)
                    .Select(x => x.StepName + ":" + x.Status + ":" + x.Attempt).ToListAsync();
                lifecycle = await db.WorkflowLifecycleEvents.AsNoTracking().Where(x => x.RunId == run).OrderBy(x => x.Id).Select(x => x.EventType).ToListAsync();
            }
            else
            {
                var r = await db.OperationStartRequests.AsNoTracking().SingleAsync(x => x.RunId == run);
                (request, claimedBy) = (r.Status, r.ClaimedBy);
                instance = (await db.OperationInstances.AsNoTracking().SingleAsync(x => x.Id == id)).Status;
                steps = await db.OperationStepInstances.AsNoTracking().Where(x => x.OperationInstanceId == id).OrderBy(x => x.StartedAt)
                    .Select(x => x.StepName + ":" + x.Status + ":" + x.Attempt).ToListAsync();
                lifecycle = await db.OperationLifecycleEvents.AsNoTracking().Where(x => x.RunId == run).OrderBy(x => x.Id).Select(x => x.EventType).ToListAsync();
            }

            return new State(
                [row.Status, request, instance],
                steps,
                [.. lifecycle.Select(x => x[(x.LastIndexOf('.') + 1)..])],
                await db.PlatformEvents.AsNoTracking().Where(x => x.Type == EventType).Select(x => x.Severity).ToListAsync(),
                await db.OperationGroups.AsNoTracking().Where(x => x.RunId == run).Select(x => x.Status).ToListAsync(),
                await db.OperationItems.AsNoTracking().CountAsync(x => x.RunId == run),
                claimedBy,
                row.FailureSummary);
        }

        public async Task WaitForAsync(Func<State, bool> done, TimeSpan limit)
        {
            var clock = Stopwatch.StartNew();
            while (!done(await ReadAsync()))
            {
                clock.Elapsed.Should().BeLessThan(limit);
                await Task.Delay(250);
            }
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var owned in _owned)
                await owned.DisposeAsync();
            await Scratch.DisposeAsync();
        }
    }

    private sealed class Definitions(TimeSpan? timeLimit, bool safeToRepeat, int? repeatLimit, string operationName) : IModule, IOperationDefinitionProvider, IWorkflowDefinitionResolver, IOperationRegistryService
    {
        private OperationDefinition Act { get; } =
            new(new OperationId("Test.Act"), operationName, "Test", OperationCategory.Command, null, []) { TimeLimit = timeLimit, SafeToRepeat = safeToRepeat, RepeatLimit = repeatLimit };

        private WorkflowDefinition Flow { get; } = new(new WorkflowDefinitionId("Test.Flow"), "Flow", "Test", ["one", "two"])
        {
            StepTimeLimits = timeLimit is { } limit ? new Dictionary<string, TimeSpan> { ["one"] = limit, ["two"] = limit } : new Dictionary<string, TimeSpan>(),
            StepsSafeToRepeat = safeToRepeat ? ["one", "two"] : [],
            StepRepeatLimits = repeatLimit is { } repeats ? new Dictionary<string, int> { ["one"] = repeats, ["two"] = repeats } : new Dictionary<string, int>()
        };

        public ModuleManifest GetManifest() => new("Test", "Test", "1.0.0", "");

        public IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(CancellationToken cancellationToken = default) => new[] { Flow }.ToAsyncEnumerable();

        public IAsyncEnumerable<OperationDefinition> GetOperationsAsync(CancellationToken cancellationToken = default) => new[] { Act }.ToAsyncEnumerable();

        public ValueTask<WorkflowDefinition?> GetByIdAsync(WorkflowDefinitionId id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkflowDefinition?>(Flow);

        public ValueTask<IReadOnlyList<OperationDefinition>> ListAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<OperationDefinition>>([Act]);
        public ValueTask<OperationDefinition?> GetOperationAsync(OperationId operationId, CancellationToken cancellationToken = default) => ValueTask.FromResult<OperationDefinition?>(Act);
        public ValueTask<IReadOnlyList<OperationDefinition>> GetByModuleAsync(string moduleId, CancellationToken cancellationToken = default) => ListAsync(cancellationToken);
        public ValueTask RegisterAsync(OperationDefinition definition, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    /// <summary>A dependency the worker asks for but these runs never use.</summary>
    public class Unused<T> : DispatchProxy
        where T : class
    {
        public static T Create() => DispatchProxy.Create<T, Unused<T>>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new NotSupportedException($"{typeof(T).Name}.{targetMethod?.Name}");
    }

    /// <summary>While active, no connection of this worker opens.</summary>
    private sealed class Outage : DbConnectionInterceptor
    {
        public volatile bool Active;

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
            Active ? throw new TimeoutException("The database is away.") : ValueTask.FromResult(result);
    }

    /// <summary>Every commit succeeds on the server, and the client then gets this error instead of the answer.</summary>
    private sealed class LostCommitAnswers(Exception error) : DbTransactionInterceptor
    {
        public int Count;

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            throw error;
        }
    }

    /// <summary>When armed, does something once, inside the transaction and before the changes are written.</summary>
    private sealed class BeforeSaving(Func<DbContext, Task> act) : SaveChangesInterceptor
    {
        public volatile bool Armed;
        public int Fired;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!Armed)
                return result;
            Armed = false;
            Fired++;
            await act(eventData.Context!);
            return result;
        }
    }

    /// <summary>When armed, does something once, right after a step's claim was found to hold.</summary>
    private sealed class AfterClaimCheck(Func<DbConnection, Task> act) : DbCommandInterceptor
    {
        public volatile bool Armed;
        public int Fired;

        public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command, DataReaderClosingEventData eventData, InterceptionResult result)
        {
            if (!Armed || !command.CommandText.Contains("UPDLOCK", StringComparison.Ordinal))
                return result;
            Armed = false;
            Fired++;
            await eventData.DataReader.CloseAsync();
            await act(eventData.Context!.Database.GetDbConnection());
            return result;
        }
    }

    /// <summary>When armed, does something once, just before a commit is sent.</summary>
    private sealed class BeforeCommit(Func<Task> act) : DbTransactionInterceptor
    {
        public volatile bool Armed;
        public int Fired;

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (!Armed)
                return result;
            Armed = false;
            Fired++;
            await act();
            return result;
        }
    }
}
