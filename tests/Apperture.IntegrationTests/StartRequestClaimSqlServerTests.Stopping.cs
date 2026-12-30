using System.Data.Common;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Domain.Workflow;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimePlane.Engine.Claims;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Apperture.IntegrationTests;

/// <summary>What ends a running step early: its time limit, a cancel, or a worker that stops. Also what happens to a step that ignores it.</summary>
public sealed partial class StartRequestClaimSqlServerTests
{
    private static StepExecutionOptions StepSettings(double graceSeconds = 5, double shutdownWaitSeconds = 0) => new()
    {
        StopGrace = TimeSpan.FromSeconds(graceSeconds),
        ShutdownWait = TimeSpan.FromSeconds(shutdownWaitSeconds),
        CancelCheckInterval = TimeSpan.FromMilliseconds(200)
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_step_at_its_time_limit_is_stopped_and_fails_the_run(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.TimeLimit = TimeSpan.FromSeconds(1);
        await bench.SeedAsync();
        var calls = 0;
        var worker = bench.Worker("A", async (step, stop) =>
        {
            calls++;
            await step.BeginGroupAsync();
            await step.EmitAsync(PlatformEventSeverities.Info);
            await step.EmitAsync(PlatformEventSeverities.Warning);
            await Task.Delay(Timeout.Infinite, stop);
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        calls.Should().Be(1);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("failed");
        state.Steps.Should().Equal($"{bench.FirstStep}:failed:{bench.FirstAttempt}");
        state.Failure.Should().Contain("time limit of 1 second").And.Contain("may have done some of its work");
        state.Events.Should().Equal(PlatformEventSeverities.Warning);
        state.Groups.Should().Equal("Failed");
        (await bench.Worker("B", (_, _) => Task.CompletedTask).TryClaimAsync()).Should().BeFalse("a repeat would reach the limit again");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_step_that_finishes_after_its_time_limit_is_done(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.TimeLimit = TimeSpan.FromSeconds(1);
        await bench.SeedAsync();
        var worker = bench.Worker("A", async (_, stop) => await Task.Delay(Timeout.Infinite, stop).ContinueWith(_ => { }, TaskScheduler.Default));
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    /// <summary>The worker is the hosted one, so this also shows that it hands the saved limits to both processors.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_time_limit_of_an_integration_replaces_a_longer_one_of_the_module(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.TimeLimit = TimeSpan.FromHours(1);
        bench.Integration = "int-a";
        await bench.SaveTimeLimitAsync("int-a", "\"00:00:01\"");
        await bench.SeedAsync();
        await using var services = bench.Services((_, stop) => Task.Delay(Timeout.Infinite, stop));
        using var worker = bench.HostedWorker(services);

        await worker.StartAsync(default);
        await bench.WaitForAsync(x => x.Statuses.All(s => s == "failed"), TimeSpan.FromSeconds(30));
        await worker.StopAsync(default);

        (await bench.ReadAsync()).Failure.Should().Contain("time limit of 1 second");
    }

    [Theory]
    [InlineData(true, "int-a", "\"01:00:00\"", "completed")]
    [InlineData(false, "int-a", "\"01:00:00\"", "completed")]
    [InlineData(true, "int-b", "\"01:00:00\"", "failed")]
    [InlineData(false, "int-b", "\"01:00:00\"", "failed")]
    [InlineData(true, "int-a", "\"soon\"", "failed")]
    [InlineData(false, "int-a", "\"soon\"", "failed")]
    [InlineData(true, "int-a", "\"00:00:00\"", "failed")]
    [InlineData(false, "int-a", "\"00:00:00\"", "failed")]
    public async Task Only_a_usable_limit_of_the_same_integration_gives_a_step_more_time(bool workflow, string savedFor, string valueJson, string expected)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi: true);
        bench.TimeLimit = TimeSpan.FromSeconds(1);
        bench.Integration = "int-a";
        await bench.SaveTimeLimitAsync(savedFor, valueJson);
        await bench.SeedAsync();
        var worker = bench.Worker("A", (step, stop) => step.Name == bench.FirstStep ? Task.Delay(TimeSpan.FromSeconds(3), stop) : Task.CompletedTask);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        (await bench.ReadAsync()).Statuses.Should().AllBe(expected);
    }

    /// <summary>The handler blocks its thread and never looks at the token. The worker must not wait for it, and it must not change the run.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_step_that_ignores_its_time_limit_is_left_behind(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.TimeLimit = TimeSpan.FromSeconds(1);
        bench.Steps = StepSettings(graceSeconds: 1);
        await bench.SeedAsync();
        using var release = new ManualResetEventSlim();
        var late = new TaskCompletionSource<(Exception? Item, Exception? Event)>();
        var worker = bench.Worker("A", async (step, _) =>
        {
            var group = await step.BeginGroupAsync();
            release.Wait(TimeSpan.FromMinutes(1), CancellationToken.None);
            late.SetResult((
                await Record.ExceptionAsync(() => step.AddItemAsync(group, 1)),
                await Record.ExceptionAsync(() => step.EmitAsync(PlatformEventSeverities.Error))));
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("failed");
        state.Failure.Should().Contain("may still be working");
        release.Set();
        var refused = await late.Task.WaitAsync(TimeSpan.FromSeconds(30));
        refused.Item.Should().BeOfType<StartClaimLostException>();
        refused.Event.Should().BeOfType<InvalidOperationException>();
        state = await bench.ReadAsync();
        state.Items.Should().Be(0);
        state.Events.Should().BeEmpty();
        state.Statuses.Should().AllBe("failed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_cancel_reaches_the_running_step(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var calls = 0;
        var worker = bench.Worker("A", async (step, stop) =>
        {
            calls++;
            await step.BeginGroupAsync();
            await bench.RequestCancelAsync();
            await Task.Delay(Timeout.Infinite, stop);
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        calls.Should().Be(1);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("cancelled");
        state.Steps.Should().Equal($"{bench.FirstStep}:cancelled:{bench.FirstAttempt}");
        state.Lifecycle.Should().Equal("started", "cancelled");
        state.Groups.Should().Equal("Failed");
        state.ClaimedBy.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_step_that_ignores_a_cancel_is_left_behind(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.Steps = StepSettings(graceSeconds: 1);
        await bench.SeedAsync();
        var release = new TaskCompletionSource();
        var worker = bench.Worker("A", async (_, _) =>
        {
            await bench.RequestCancelAsync();
            await release.Task;
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        (await bench.ReadAsync()).Statuses.Should().AllBe("cancelled");
        await using var db = bench.Scratch.NewDb();
        var error = workflow
            ? await db.WorkflowStepInstances.Select(x => x.Error).SingleAsync()
            : await db.OperationStepInstances.Select(x => x.Error).SingleAsync();
        error.Should().Contain("may still be working");
        release.SetResult();
    }

    /// <summary>The step gets time to finish. The next step belongs to another worker, which does not have to wait for the claim to run out.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_stopping_worker_lets_its_step_finish_and_hands_the_run_over(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.Steps = StepSettings(shutdownWaitSeconds: 30);
        await bench.SeedAsync();
        using var stopping = new CancellationTokenSource();
        var told = false;
        var worker = bench.Worker("A", async (_, stop) =>
        {
            await stopping.CancelAsync();
            await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);
            told = stop.IsCancellationRequested;
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        await Record.ExceptionAsync(() => worker.ProcessAsync(stopping.Token)).WaitAsync(TimeSpan.FromSeconds(60));

        told.Should().BeFalse();
        var state = await bench.ReadAsync();
        state.Steps.Should().Equal($"{bench.FirstStep}:completed:{bench.FirstAttempt}");
        state.Statuses.Should().AllBe(workflow ? "running" : "completed");
        if (!workflow)
            return;

        var next = bench.Worker("B", (_, _) => Task.CompletedTask);
        (await next.TryClaimAsync()).Should().BeTrue();
        await next.ProcessAsync();
        state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Steps.Should().Equal("one:completed:1", "two:completed:1");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_run_is_not_handed_over_while_its_step_ignores_the_stop(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        bench.Steps = StepSettings(graceSeconds: 1);
        await bench.SeedAsync();
        using var stopping = new CancellationTokenSource();
        using var release = new ManualResetEventSlim();
        // Never gives its thread back, so the worker must not be on it.
        var worker = bench.Worker("A", (_, _) =>
        {
            stopping.Cancel();
            release.Wait(TimeSpan.FromMinutes(1), CancellationToken.None);
            return Task.CompletedTask;
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync(stopping.Token).WaitAsync(TimeSpan.FromSeconds(30));

        (await bench.Worker("B", (_, _) => Task.CompletedTask).TryClaimAsync()).Should().BeFalse();
        (await bench.ReadAsync()).Statuses.Should().AllBe("running");
        release.Set();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_shutdown_request_is_seen_while_a_step_runs(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var running = new TaskCompletionSource();
        await using var services = bench.Services(async (_, stop) =>
        {
            running.TrySetResult();
            await Task.Delay(Timeout.Infinite, stop);
        });
        var lifetime = new Lifetime();
        using var worker = bench.HostedWorker(services, lifetime);
        await worker.StartAsync(default);
        await running.Task.WaitAsync(TimeSpan.FromSeconds(30));

        await using (var db = bench.Scratch.NewDb())
        {
            db.RuntimeControlRequests.Add(new RuntimeControlRequestEntity { RuntimeId = "any", RequestedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        await lifetime.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await worker.StopAsync(default);
        await using var read = bench.Scratch.NewDb();
        (await read.RuntimeControlRequests.SingleAsync()).Status.Should().Be(RuntimeControlStatusNames.Applied);
        (await bench.Worker("B", (_, _) => Task.CompletedTask).TryClaimAsync()).Should().BeTrue("the step stopped, so the run was handed over");
    }

    /// <summary>What a database that is starting or recovering answers. It says nothing about the step's result.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_login_refused_before_a_save_is_no_refusal_of_the_result(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var fault = new RefusedLogin(await bench.RefusedLoginAsync());
        var calls = 0;
        var worker = bench.Worker("A", (_, _) =>
        {
            calls++;
            fault.Armed = true;
            return Task.CompletedTask;
        }, fault);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        fault.Fired.Should().Be(bench.StepNames.Length);
        calls.Should().Be(bench.StepNames.Length);
        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_dedupe_key_saved_by_another_writer_in_the_meantime_fails_nothing(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var fault = new BeforeSaving(async _ =>
        {
            await using var db = bench.Scratch.NewDb();
            await new SqlPlatformEventStore(db).AppendAsync(Step.Event(PlatformEventSeverities.Info, null, null, "key"));
        });
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            if (step.Name != bench.FirstStep)
                return;
            await step.EmitAsync(PlatformEventSeverities.Info, dedupeKey: "key");
            await step.EmitAsync(PlatformEventSeverities.Info, dedupeKey: "KEY ");
            // Nobody else saves this one, so only the step's own two events can meet.
            await step.EmitAsync(PlatformEventSeverities.Info, dedupeKey: "own");
            await step.EmitAsync(PlatformEventSeverities.Info, dedupeKey: "OWN ");
            // SQL Server finds these equal, and .NET does not.
            await step.EmitAsync(PlatformEventSeverities.Info, dedupeKey: "\uFF11");
            await step.EmitAsync(PlatformEventSeverities.Info, dedupeKey: "1");
            fault.Armed = true;
        }, fault);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        fault.Fired.Should().Be(1);
        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Events.Should().HaveCount(3);
    }

    /// <summary>EF itself tries again after a broken connection, but not after a time-out.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_connection_lost_while_checking_what_was_saved_changes_nothing(bool workflow, bool rcsi)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi);
        await bench.SeedAsync();
        var lost = new LostCommitAnswers(new TimeoutException("No answer."));
        var timeOut = await bench.TimeOutAsync();
        var check = new BeforeCheck(() => Task.FromException(timeOut));
        var calls = 0;
        var worker = bench.Worker("A", (_, _) =>
        {
            calls++;
            check.Armed = true;
            return Task.CompletedTask;
        }, lost, check);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        check.Fired.Should().BeGreaterThan(0);
        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Lifecycle.Should().Equal("started", "completed");
    }

    /// <summary>A database that restarts during a commit refuses the login of the check. The step is done, whether the commit arrived or not.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_login_refused_while_checking_what_was_saved_changes_nothing(bool workflow, bool arrived)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi: true);
        await bench.SeedAsync();
        var fault = new RefusedLogin(await bench.RefusedLoginAsync());
        var restart = new Restart(arrived, () => fault.Armed = true);
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            await step.EmitAsync(PlatformEventSeverities.Info);
            restart.Armed = true;
        }, fault, restart);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        fault.Fired.Should().Be(bench.StepNames.Length);
        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Lifecycle.Should().Equal("started", "completed");
        state.Events.Should().HaveCount(bench.StepNames.Length);
    }

    /// <summary>The outage outlasts the retries of one save, but not the claim. Without more patience the finished step would run again.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_finished_step_outlives_an_outage_shorter_than_its_claim(bool workflow, bool committed)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi: true);
        await bench.SeedAsync();
        var outage = new Outage();
        var restart = new Restart(arrived: true, BeginOutage);
        var calls = 0;
        var worker = bench.Worker("A", async (step, _) =>
        {
            calls++;
            await step.EmitAsync(PlatformEventSeverities.Info);
            if (step.Name != bench.FirstStep)
                return;
            if (committed)
                restart.Armed = true;
            else
                BeginOutage();
        }, outage, restart);
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        calls.Should().Be(bench.StepNames.Length);
        var state = await bench.ReadAsync();
        state.Statuses.Should().AllBe("completed");
        state.Lifecycle.Should().Equal("started", "completed");
        state.Events.Should().HaveCount(bench.StepNames.Length);

        void BeginOutage()
        {
            outage.Active = true;
            _ = Task.Delay(TimeSpan.FromSeconds(2.5)).ContinueWith(_ => outage.Active = false, TaskScheduler.Default);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_saved_limit_is_cut_to_the_maximum_of_the_worker(bool workflow)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi: true);
        bench.Steps = new StepExecutionOptions
        {
            DefaultTimeLimit = TimeSpan.FromSeconds(1), MaxTimeLimit = TimeSpan.FromSeconds(1), StopGrace = TimeSpan.FromSeconds(5)
        };
        bench.Integration = "int-a";
        await bench.SaveTimeLimitAsync("int-a", "\"01:00:00\"");
        await bench.SeedAsync();
        var worker = bench.Worker("A", (_, stop) => Task.Delay(Timeout.Infinite, stop));
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        (await bench.ReadAsync()).Failure.Should().Contain("time limit of 1 second");
    }

    /// <summary>The run stays "running" for whoever takes it next, so the run itself does not keep the step out.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_step_left_behind_by_a_stopping_worker_saves_nothing_more(bool workflow)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi: true);
        bench.Steps = StepSettings(graceSeconds: 1);
        await bench.SeedAsync();
        using var stopping = new CancellationTokenSource();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<Exception?>();
        var worker = bench.Worker("A", async (step, _) =>
        {
            var group = await step.BeginGroupAsync();
            await stopping.CancelAsync();
            await release.Task;
            late.SetResult(await Record.ExceptionAsync(() => step.AddItemAsync(group, 1)));
        });
        (await worker.TryClaimAsync()).Should().BeTrue();
        await worker.ProcessAsync(stopping.Token).WaitAsync(TimeSpan.FromSeconds(30));

        release.SetResult();

        (await late.Task.WaitAsync(TimeSpan.FromSeconds(30))).Should().BeOfType<StartClaimLostException>();
        var state = await bench.ReadAsync();
        state.Items.Should().Be(0);
        state.Statuses.Should().AllBe("running");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_worker_goes_on_when_its_step_ignores_that_the_run_was_taken(bool workflow)
    {
        await using var bench = await Bench.CreateAsync(workflow, rcsi: true);
        bench.Steps = StepSettings(graceSeconds: 1);
        await bench.SeedAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var other = bench.Worker("B", (_, _) => Task.CompletedTask);
        var worker = bench.Worker("A", async (_, _) =>
        {
            await bench.ExpireClaimAsync();
            (await other.TryClaimAsync()).Should().BeTrue();
            await release.Task;
        });
        (await worker.TryClaimAsync()).Should().BeTrue();

        await worker.ProcessAsync().WaitAsync(TimeSpan.FromSeconds(30));

        (await bench.ReadAsync()).ClaimedBy.Should().Be("B");
        await other.ProcessAsync();
        release.SetResult();
        (await bench.ReadAsync()).Statuses.Should().AllBe("completed");
    }

    /// <summary>When armed, breaks the contact once at a commit, before or after the server got it.</summary>
    private sealed class Restart(bool arrived, Action then) : DbTransactionInterceptor
    {
        public volatile bool Armed;

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (!arrived)
                Break();
            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (arrived)
                Break();
            return Task.CompletedTask;
        }

        private void Break()
        {
            if (!Armed)
                return;
            Armed = false;
            then();
            throw new TimeoutException("No answer.");
        }
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ApplicationStarted => default;
        public CancellationToken ApplicationStopping => default;
        public CancellationToken ApplicationStopped => default;
        public void StopApplication() => Stopped.TrySetResult();
    }

    /// <summary>When armed, refuses the next connection once.</summary>
    private sealed class RefusedLogin(SqlException error) : DbConnectionInterceptor
    {
        public volatile bool Armed;
        public int Fired;

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (!Armed)
                return ValueTask.FromResult(result);
            Armed = false;
            Fired++;
            throw error;
        }
    }

    /// <summary>When armed, does something once, just before the worker reads back whether a commit arrived.</summary>
    private sealed class BeforeCheck(Func<Task> act) : DbCommandInterceptor
    {
        public volatile bool Armed;
        public int Fired;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!Armed || !command.CommandText.Contains("SELECT RowVersion", StringComparison.Ordinal))
                return result;
            Armed = false;
            Fired++;
            await act();
            return result;
        }
    }
}
