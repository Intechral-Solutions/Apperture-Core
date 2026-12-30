using System.Text.RegularExpressions;
using Apperture.Core.Application.OperationItems;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Domain.Workflow;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Engine.Claims;
using Apperture.UnitTests.Audit;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Apperture.UnitTests.Runtime;

/// <summary>The parts of a claim that need no SQL Server. The rules themselves are shown in <c>StartRequestClaimSqlServerTests</c>.</summary>
public sealed class StartRequestClaimTests
{
    [Theory]
    [InlineData(120, 30, true)]
    [InlineData(90, 30, true)]
    [InlineData(89, 30, false)]
    [InlineData(120, 0, false)]
    [InlineData(86_400, 30, true)]
    [InlineData(86_401, 30, false)]
    public void Settings_that_could_lose_a_run_are_refused(int lease, int renew, bool usable)
    {
        var options = new WorkflowStartRequestLeaseOptions { LeaseDuration = TimeSpan.FromSeconds(lease), RenewInterval = TimeSpan.FromSeconds(renew) };

        (options.FindProblem() is null).Should().Be(usable);
    }

    [Fact]
    public void The_default_settings_are_usable()
    {
        new WorkflowStartRequestLeaseOptions().FindProblem().Should().BeNull();
        new OperationStartRequestLeaseOptions().FindProblem().Should().BeNull();
    }

    [Theory]
    [InlineData(null, null, 30)] // the worker's default
    [InlineData(null, 45, 45)] // the module author's
    [InlineData(10, 45, 10)] // the integration's own, also when it is shorter
    [InlineData(90, 45, 90)]
    [InlineData(500, 45, 120)] // never more than the worker's maximum
    [InlineData(null, 500, 120)]
    public void The_closest_time_limit_applies_up_to_the_maximum(int? integration, int? module, int expected)
    {
        var options = new StepExecutionOptions { MaxTimeLimit = TimeSpan.FromHours(2) };
        static TimeSpan? Minutes(int? value) => value is { } minutes ? TimeSpan.FromMinutes(minutes) : null;

        StepTimeLimits.Choose(Minutes(integration), Minutes(module), options).Should().Be(TimeSpan.FromMinutes(expected));
    }

    [Fact]
    public void Step_settings_that_cannot_work_are_refused()
    {
        new StepExecutionOptions().FindProblem().Should().BeNull();
        new StepExecutionOptions { DefaultTimeLimit = TimeSpan.Zero }.FindProblem().Should().Contain("DefaultTimeLimit");
        new StepExecutionOptions { MaxTimeLimit = TimeSpan.FromMinutes(1) }.FindProblem().Should().Contain("MaxTimeLimit");
        new StepExecutionOptions { MaxTimeLimit = TimeSpan.FromDays(8) }.FindProblem().Should().Contain("MaxTimeLimit");
        new StepExecutionOptions { StopGrace = TimeSpan.Zero }.FindProblem().Should().Contain("StopGrace");
        new StepExecutionOptions { ShutdownWait = TimeSpan.FromSeconds(-1) }.FindProblem().Should().Contain("ShutdownWait");
        new StepExecutionOptions { CancelCheckInterval = TimeSpan.Zero }.FindProblem().Should().Contain("CancelCheckInterval");
    }

    [Theory]
    [InlineData(1, "1 second")]
    [InlineData(1800, "30 minutes")]
    [InlineData(5400, "1 hour 30 minutes")]
    [InlineData(172800, "48 hours")]
    public void A_time_limit_is_told_in_words(int seconds, string expected) =>
        new StepTimeLimitException("Load", TimeSpan.FromSeconds(seconds), stillRunning: false, null).Message
            .Should().StartWith($"Step 'Load' reached its time limit of {expected} and was told to stop.");

    [Fact]
    public void A_failed_step_leaves_only_its_warnings_and_errors()
    {
        var events = new StepEventBuffer();
        foreach (var severity in new[] { PlatformEventSeverities.Info, PlatformEventSeverities.Warning, PlatformEventSeverities.Error, PlatformEventSeverities.Critical })
            events.Add(Event(severity));

        events.All.Should().HaveCount(4);
        events.Problems.Select(x => x.Severity).Should().Equal(PlatformEventSeverities.Warning, PlatformEventSeverities.Error, PlatformEventSeverities.Critical);
    }

    [Fact]
    public void A_step_that_has_ended_raises_no_more_events()
    {
        var events = new StepEventBuffer();
        events.Close();

        var late = () => events.Add(Event(PlatformEventSeverities.Info));

        late.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task Each_step_has_its_own_services_and_holds_its_events_back()
    {
        var seen = new List<AppertureDbContext>();
        await using var services = Services(async (scope, _) =>
        {
            seen.Add(scope.GetRequiredService<AppertureDbContext>());
            await scope.GetRequiredService<IPlatformEventStore>().AppendAsync(Event(PlatformEventSeverities.Info));
        });
        await using var worker = services.CreateAsyncScope();
        var executor = new ScopedStepExecutor(services.GetRequiredService<IServiceScopeFactory>());
        var events = new StepEventBuffer();

        await ExecuteAsync(executor, events);
        await ExecuteAsync(executor, events);

        var workerDb = worker.ServiceProvider.GetRequiredService<AppertureDbContext>();
        seen.Append(workerDb).Should().OnlyHaveUniqueItems();
        events.All.Should().HaveCount(2);
        (await workerDb.PlatformEvents.CountAsync()).Should().Be(0);

        // Outside a step the same store saves at once.
        await worker.ServiceProvider.GetRequiredService<IPlatformEventStore>().AppendAsync(Event(PlatformEventSeverities.Info));
        (await workerDb.PlatformEvents.CountAsync()).Should().Be(1);
    }

    [Fact]
    public void The_worker_replaces_the_event_and_item_stores_after_they_are_registered()
    {
        var program = RepositorySource.Find("Apperture.RuntimeHost/Apperture.RuntimeHost.Windows/Apperture.RuntimeHost.Windows.WorkerHost/Program.cs")!.Code;
        int At(string call) => Regex.Matches(program, Regex.Escape(call)).Should().ContainSingle(call).Subject.Index;

        At(".AddClaimedStepExecution(").Should().BeGreaterThan(At(".AddRuntimePlatformEvents(")).And.BeGreaterThan(At(".AddOperationItemizationPersistence("));
        program.Should().NotContain("AddScoped<IPlatformEventStore").And.NotContain("AddScoped<IOperationItemStore");
    }

    [Fact]
    public void The_worker_runs_every_step_in_a_scope_of_its_own() =>
        RepositorySource.Find("Apperture.RuntimeHost/Apperture.RuntimeHost.Windows/Apperture.RuntimeHost.Windows.WorkerHost/StartRequestWorker.cs")!.Code
            .Should().Contain("new ScopedStepExecutor(_scopeFactory)").And.NotContain("GetRequiredService<IWorkflowExecutor>");

    [Theory]
    [InlineData(-2, 11, true)] // client time-out
    [InlineData(0, 20, true)] // broken transport
    [InlineData(596, 21, true)] // session killed
    [InlineData(2627, 14, false)] // duplicate key
    [InlineData(8152, 16, false)] // value too long
    public void Only_an_answer_from_the_server_counts_as_a_refusal(int number, byte severity, bool lost) =>
        SqlContact.IsLost(number, severity).Should().Be(lost);

    private static async Task ExecuteAsync(IWorkflowExecutor executor, StepEventBuffer events)
    {
        var now = DateTimeOffset.UtcNow;
        var claim = new StartClaim(StartClaimSql.WorkflowTable, "run-1", 1, 0);
        await executor.ExecuteStepAsync(
            new WorkflowDefinition(new WorkflowDefinitionId("Test.Flow"), "Flow", "Test", ["one"]), "one",
            new WorkflowInstance(new WorkflowInstanceId("i"), new WorkflowDefinitionId("Test.Flow"), "running", now, now, null, "one", 1),
            null, null, new ClaimedStepExecutionScope(claim, events), default);
    }

    private static ServiceProvider Services(Func<IServiceProvider, CancellationToken, Task> step)
    {
        var name = Guid.NewGuid().ToString("N");
        var services = new ServiceCollection();
        services.AddDbContext<AppertureDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddClaimedStepExecution();
        services.AddScoped<IWorkflowExecutor>(sp => new DelegateExecutor(sp, step));
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static PlatformEventEnvelope Event(string severity)
    {
        var now = DateTimeOffset.UtcNow;
        return new PlatformEventEnvelope(
            PlatformEventId.New(), "test.event", "test", "1.0", "application/json", "{}", now, now, severity, null, null, null, null, null, null, null, null, null, null);
    }

    private sealed class DelegateExecutor(IServiceProvider scope, Func<IServiceProvider, CancellationToken, Task> step) : IWorkflowExecutor
    {
        public async ValueTask<object?> ExecuteStepAsync(
            WorkflowDefinition definition, string stepName, WorkflowInstance instance, IReadOnlyDictionary<string, object?>? parameters,
            string? integrationId, WorkflowStepExecutionScope? executionScope, CancellationToken cancellationToken)
        {
            await step(scope, cancellationToken);
            return null;
        }
    }
}
