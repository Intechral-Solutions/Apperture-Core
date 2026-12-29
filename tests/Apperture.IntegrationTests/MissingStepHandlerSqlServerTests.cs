using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Workflow;
using Apperture.IntegrationTests.Audit;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Engine;
using Apperture.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Apperture.IntegrationTests;

/// <summary>The failure of a step without a handler is committed to SQL Server: run, request, step and lifecycle event agree.</summary>
[Collection(SqlServerIntegrationCollection.Name)]
public sealed class MissingStepHandlerSqlServerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Workflow_failure_is_committed(bool rcsi)
    {
        await using var scratch = await AuditIsolation.CreateAsync("Apperture_StepHandler", rcsi);
        var now = DateTimeOffset.UtcNow;
        await using (var db = scratch.NewDb())
        {
            db.WorkflowStartRequests.Add(new WorkflowStartRequestEntity { RunId = "run-1", WorkflowInstanceId = "inst-1", WorkflowDefinitionId = "Test.Flow", CreatedAt = now, Status = WorkflowLifecycleStatusNames.Requested });
            db.WorkflowInstances.Add(new WorkflowInstanceEntity { Id = "inst-1", DefinitionId = "Test.Flow", Status = WorkflowLifecycleStatusNames.Requested, CreatedAt = now, UpdatedAt = now });
            db.OperationRuns.Add(new OperationRunEntity { Id = "run-1", WorkflowInstanceId = "inst-1", DefinitionId = "Test.Flow", Status = WorkflowLifecycleStatusNames.Requested, CreatedAt = now });
            await db.SaveChangesAsync();
        }

        // A context of its own, as in the worker: the claim is a direct UPDATE that a context tracking the seeded rows would not see.
        await using (var db = scratch.NewDb())
        {
            var processor = new WorkflowStartRequestProcessor(db, Executor(), new Definitions(), "worker", Options.Create(new WorkflowStartRequestLeaseOptions()), procedures: null);
            (await processor.TryClaimAsync("run-1")).Should().BeTrue();
            await processor.ProcessClaimedAsync("run-1");
        }

        await using var read = scratch.NewDb();
        await AssertRunFailedAsync(read, "Only");
        (await read.WorkflowStartRequests.SingleAsync()).Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        (await read.WorkflowStepInstances.SingleAsync()).Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        (await read.WorkflowLifecycleEvents.Select(x => x.EventType).ToListAsync())
            .Should().Contain(WorkflowLifecycleEventNames.Failed).And.NotContain(WorkflowLifecycleEventNames.Completed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Operation_failure_is_committed(bool rcsi)
    {
        await using var scratch = await AuditIsolation.CreateAsync("Apperture_StepHandler", rcsi);
        var now = DateTimeOffset.UtcNow;
        await using (var db = scratch.NewDb())
        {
            db.OperationStartRequests.Add(new OperationStartRequestEntity { RunId = "run-1", OperationInstanceId = "inst-1", OperationDefinitionId = "Test.Act", CreatedAt = now, Status = WorkflowLifecycleStatusNames.Requested });
            db.OperationInstances.Add(new OperationInstanceEntity { Id = "inst-1", DefinitionId = "Test.Act", Status = WorkflowLifecycleStatusNames.Requested, CreatedAt = now, UpdatedAt = now });
            db.OperationRuns.Add(new OperationRunEntity { Id = "run-1", WorkflowInstanceId = "inst-1", DefinitionId = "Test.Act", Status = WorkflowLifecycleStatusNames.Requested, CreatedAt = now });
            await db.SaveChangesAsync();
        }

        // A context of its own, as in the worker: the claim is a direct UPDATE that a context tracking the seeded rows would not see.
        await using (var db = scratch.NewDb())
        {
            var processor = new OperationStartRequestProcessor(db, Executor(), new Definitions(), "worker", Options.Create(new OperationStartRequestLeaseOptions()), procedures: null);
            (await processor.TryClaimAsync("run-1")).Should().BeTrue();
            await processor.ProcessClaimedAsync("run-1");
        }

        await using var read = scratch.NewDb();
        await AssertRunFailedAsync(read, "Act");
        (await read.OperationStartRequests.SingleAsync()).Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        (await read.OperationStepInstances.SingleAsync()).Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        (await read.OperationLifecycleEvents.Select(x => x.EventType).ToListAsync())
            .Should().Contain(OperationLifecycleEventNames.Failed).And.NotContain(OperationLifecycleEventNames.Completed);
    }

    private static async Task AssertRunFailedAsync(AppertureDbContext db, string step)
    {
        var run = await db.OperationRuns.SingleAsync();
        run.Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        run.FailureSummary.Should().Contain($"Step '{step}' did not run");
    }

    private static DefaultWorkflowExecutor Executor() => new(new NoSlots(), new StepHandlerRegistry());

    private sealed class Definitions : IWorkflowDefinitionResolver, IOperationRegistryService
    {
        private static readonly OperationDefinition Act = new(new OperationId("Test.Act"), "Act", "Test.Module", OperationCategory.Command, null, []);

        public ValueTask<WorkflowDefinition?> GetByIdAsync(WorkflowDefinitionId id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkflowDefinition?>(new WorkflowDefinition(id, "Flow", "Test.Module", ["Only"]));

        public ValueTask<IReadOnlyList<OperationDefinition>> ListAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<IReadOnlyList<OperationDefinition>>([Act]);
        public ValueTask<OperationDefinition?> GetOperationAsync(OperationId operationId, CancellationToken cancellationToken = default) => ValueTask.FromResult<OperationDefinition?>(Act);
        public ValueTask<IReadOnlyList<OperationDefinition>> GetByModuleAsync(string moduleId, CancellationToken cancellationToken = default) => ListAsync(cancellationToken);
        public ValueTask RegisterAsync(OperationDefinition definition, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class NoSlots : IRuntimeSlotResolver
    {
        public ValueTask<T?> ResolveSlotAsync<T>(string moduleId, string slotName, CancellationToken cancellationToken = default) where T : class => ValueTask.FromResult<T?>(null);
        public ValueTask<T?> ResolveSlotAsync<T>(string moduleId, string slotName, string? integrationId, CancellationToken cancellationToken = default) where T : class => ValueTask.FromResult<T?>(null);
    }
}
