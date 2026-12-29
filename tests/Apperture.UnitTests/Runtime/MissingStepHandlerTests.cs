using System.Text.Json;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Workflow;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Engine;
using Apperture.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Apperture.UnitTests.Runtime;

/// <summary>A step without a handler did not run, so it must fail its run. A handler that returns null did run, and completes.</summary>
public sealed class MissingStepHandlerTests
{
    private const string ModuleId = "Test.Module";

    [Fact]
    public async Task Workflow_fails_at_the_step_without_a_handler_and_runs_nothing_after_it()
    {
        await using var db = NewDb();
        SeedWorkflow(db);
        var handler = new NullHandler();
        var events = new CapturedEvents();

        await RunWorkflowAsync(db, Registry(("First", handler), ("Third", handler)), events, "First", "Second", "Third");

        var run = await db.OperationRuns.SingleAsync();
        run.Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        run.CompletedAt.Should().NotBeNull();
        run.FailureSummary.Should().Be($"Step 'Second' did not run because module '{ModuleId}' has no handler for it on this worker.");
        (await db.WorkflowInstances.SingleAsync()).Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        (await db.WorkflowStartRequests.SingleAsync()).Status.Should().Be(WorkflowLifecycleStatusNames.Failed);

        handler.Calls.Should().Be(1, "the third step must not run after the second failed");
        var steps = await db.WorkflowStepInstances.ToDictionaryAsync(x => x.StepName, x => x.Status);
        steps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["First"] = WorkflowLifecycleStatusNames.Completed,
            ["Second"] = WorkflowLifecycleStatusNames.Failed
        });
        (await db.WorkflowLifecycleEvents.Select(x => x.EventType).ToListAsync())
            .Should().Contain(WorkflowLifecycleEventNames.Failed).And.NotContain(WorkflowLifecycleEventNames.Completed);
        events.ShouldBeOneFailure("Second");
    }

    [Fact]
    public async Task Workflow_completes_when_its_handlers_return_null()
    {
        await using var db = NewDb();
        SeedWorkflow(db);
        var handler = new NullHandler();

        await RunWorkflowAsync(db, Registry(("First", handler), ("Second", handler)), new CapturedEvents(), "First", "Second");

        handler.Calls.Should().Be(2);
        (await db.OperationRuns.SingleAsync()).Status.Should().Be(WorkflowLifecycleStatusNames.Completed);
    }

    [Fact]
    public async Task Operation_without_a_handler_fails()
    {
        await using var db = NewDb();
        SeedOperation(db);
        var events = new CapturedEvents();

        await RunOperationAsync(db, new StepHandlerRegistry(), events);

        var run = await db.OperationRuns.SingleAsync();
        run.Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        run.FailureSummary.Should().Be($"Step 'Act' did not run because module '{ModuleId}' has no handler for it on this worker.");
        (await db.OperationStartRequests.SingleAsync()).Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        (await db.OperationStepInstances.SingleAsync()).Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        events.ShouldBeOneFailure("Act");
    }

    [Fact]
    public async Task Operation_completes_when_its_handler_returns_null()
    {
        await using var db = NewDb();
        SeedOperation(db);
        var handler = new NullHandler();

        await RunOperationAsync(db, Registry(("Act", handler)), new CapturedEvents());

        handler.Calls.Should().Be(1);
        (await db.OperationRuns.SingleAsync()).Status.Should().Be(WorkflowLifecycleStatusNames.Completed);
    }

    private static async Task RunWorkflowAsync(AppertureDbContext db, StepHandlerRegistry registry, CapturedEvents events, params string[] steps)
    {
        var definition = new WorkflowDefinition(new WorkflowDefinitionId("Test.Flow"), "Flow", ModuleId, steps);
        var resolver = new Mock<IWorkflowDefinitionResolver>();
        resolver.Setup(x => x.GetByIdAsync(definition.Id, It.IsAny<CancellationToken>())).ReturnsAsync(definition);
        var processor = new WorkflowStartRequestProcessor(
            db, Executor(registry), resolver.Object, "worker",
            Options.Create(new WorkflowStartRequestLeaseOptions()), procedures: null, lifecycleEmitter: events.Emitter);

        (await processor.TryClaimAsync("run-1")).Should().BeTrue();
        await processor.ProcessClaimedAsync("run-1");
    }

    private static async Task RunOperationAsync(AppertureDbContext db, StepHandlerRegistry registry, CapturedEvents events)
    {
        var definition = new OperationDefinition(new OperationId("Test.Act"), "Act", ModuleId, OperationCategory.Command, null, []);
        var operations = new Mock<IOperationRegistryService>();
        operations.Setup(x => x.GetOperationAsync(definition.Id, It.IsAny<CancellationToken>())).ReturnsAsync(definition);
        var processor = new OperationStartRequestProcessor(
            db, Executor(registry), operations.Object, "worker",
            Options.Create(new OperationStartRequestLeaseOptions()), procedures: null, lifecycleEmitter: events.Emitter);

        (await processor.TryClaimAsync("run-1")).Should().BeTrue();
        await processor.ProcessClaimedAsync("run-1");
    }

    private static DefaultWorkflowExecutor Executor(StepHandlerRegistry registry) => new(Mock.Of<IRuntimeSlotResolver>(), registry);

    private static StepHandlerRegistry Registry(params (string Step, IStepHandler Handler)[] handlers)
    {
        var registry = new StepHandlerRegistry();
        foreach (var (step, handler) in handlers)
            registry.Register(ModuleId, step, handler);
        return registry;
    }

    private static void SeedWorkflow(AppertureDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        db.WorkflowStartRequests.Add(new WorkflowStartRequestEntity { RunId = "run-1", WorkflowInstanceId = "inst-1", WorkflowDefinitionId = "Test.Flow", CreatedAt = now, Status = WorkflowLifecycleStatusNames.Requested });
        db.WorkflowInstances.Add(new WorkflowInstanceEntity { Id = "inst-1", DefinitionId = "Test.Flow", Status = WorkflowLifecycleStatusNames.Requested, CreatedAt = now, UpdatedAt = now });
        db.OperationRuns.Add(new OperationRunEntity { Id = "run-1", WorkflowInstanceId = "inst-1", DefinitionId = "Test.Flow", Status = WorkflowLifecycleStatusNames.Requested, CreatedAt = now });
        db.SaveChanges();
    }

    private static void SeedOperation(AppertureDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        db.OperationStartRequests.Add(new OperationStartRequestEntity { RunId = "run-1", OperationInstanceId = "inst-1", OperationDefinitionId = "Test.Act", CreatedAt = now, Status = WorkflowLifecycleStatusNames.Requested });
        db.OperationInstances.Add(new OperationInstanceEntity { Id = "inst-1", DefinitionId = "Test.Act", Status = WorkflowLifecycleStatusNames.Requested, CreatedAt = now, UpdatedAt = now });
        db.OperationRuns.Add(new OperationRunEntity { Id = "run-1", WorkflowInstanceId = "inst-1", DefinitionId = "Test.Act", Status = WorkflowLifecycleStatusNames.Requested, CreatedAt = now });
        db.SaveChanges();
    }

    private static AppertureDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppertureDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);

    private sealed class NullHandler : IStepHandler
    {
        public int Calls { get; private set; }

        public ValueTask<object?> ExecuteAsync(IStepExecutionContext context, IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken = default)
        {
            Calls++;
            return ValueTask.FromResult<object?>(null);
        }
    }

    private sealed class CapturedEvents
    {
        private readonly List<PlatformEventEmitRequest> _requests = [];

        public CapturedEvents()
        {
            var inner = new Mock<IPlatformEventEmitter>();
            inner.Setup(x => x.EmitAsync(It.IsAny<PlatformEventEmitRequest>(), It.IsAny<CancellationToken>()))
                .Callback<PlatformEventEmitRequest, CancellationToken>((r, _) => _requests.Add(r));
            Emitter = new ExecutionLifecyclePlatformEventEmitter(
                inner.Object,
                Options.Create(new PlatformEventsOptions { Enabled = true, ExecutionLifecycle = new ExecutionLifecycleOptions { Enabled = true } }),
                NullLogger<ExecutionLifecyclePlatformEventEmitter>.Instance);
        }

        public ExecutionLifecyclePlatformEventEmitter Emitter { get; }

        public void ShouldBeOneFailure(string stepName)
        {
            var request = _requests.Should().ContainSingle().Subject;
            request.Type.Should().Be(PlatformEventTypes.ExecutionRunFailed);
            using var data = JsonDocument.Parse(request.DataJson);
            data.RootElement.GetProperty("failureCode").GetString().Should().Be("step_handler_missing");
            data.RootElement.GetProperty("failedStepName").GetString().Should().Be(stepName);
        }
    }
}
