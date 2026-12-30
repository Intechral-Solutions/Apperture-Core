using Apperture.Core.Domain.Procedures;
using System.Data;
using System.Text.Json;
using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Workflow;
using Apperture.IntegrationTests.Audit;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Dispatch.SqlServer;
using Apperture.RuntimePlane.Engine;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Sample.HelloWorld;
using Xunit;

namespace Apperture.IntegrationTests;

/// <summary>What an operator types at launch is saved in SQL Server, reaches the step in another process and appears in the result.</summary>
[Collection(SqlServerIntegrationCollection.Name)]
public sealed class TypedLaunchInputSqlServerTests
{
    private const string Workflow = "Sample.HelloWorld.HelloWorld";
    private const string Operation = "Sample.HelloWorld.DoWork";
    private const string Greet = "Sample.HelloWorld.procedures.greet";
    private const string Ping = "Sample.HelloWorld.procedures.opPing";

    private static readonly IModule[] Modules = [new HelloWorldModule()];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_name_typed_for_a_workflow_appears_in_its_result(bool rcsi)
    {
        await using var scratch = await AuditIsolation.CreateAsync("Apperture_TypedInput", rcsi);
        string runId;
        await using (var db = scratch.NewDb())
        {
            // The demo event needs a platform event store; switching it off also shows that a typed "false" reaches the step.
            var values = await CheckAsync(c => c.ResolveAsync(
                new LaunchTarget(ProcedureLaunchKind.Workflow, Workflow, Greet), "int-1", Body("""{"name":"Ada","emitDemoPlatformEvent":false}"""), InputSources.Entered));
            var started = await new WorkflowStartDispatchService(new WorkflowDefinitionResolver(Modules), new SqlWorkflowPersistence(db), db)
                .StartAsync(new StartWorkflowRequest(new WorkflowDefinitionId(Workflow), values, null, null, ProcedureId: Greet));
            runId = started!.RunId.Value;
        }

        await RunWorkflowAsync(scratch, runId);

        await AssertCompletedAsync(scratch, "HelloWorld workflow completed for Ada.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_name_typed_for_an_operation_appears_in_its_result(bool rcsi)
    {
        await using var scratch = await AuditIsolation.CreateAsync("Apperture_TypedInput", rcsi);
        string runId;
        await using (var db = scratch.NewDb())
        {
            var values = await CheckAsync(c => c.ResolveAsync(
                new LaunchTarget(ProcedureLaunchKind.Operation, Operation, Ping), "int-1", Body("""{"message":"hi","name":"Ada"}"""), InputSources.Entered));
            var started = await new OperationStartDispatchService(new OperationRegistryService(Modules), db)
                .StartAsync(new StartOperationRequest(Operation, values, null, null, ProcedureId: Ping));
            runId = started!.RunId.Value;
        }

        await using (var db = scratch.NewDb())
        {
            var processor = new OperationStartRequestProcessor(
                db, Executor(scratch), new OperationRegistryService(Modules), "worker", Options.Create(new OperationStartRequestLeaseOptions()),
                procedures: new ProcedureRegistryService(Modules));
            (await processor.TryClaimAsync(runId)).Should().BeTrue();
            await processor.ProcessClaimedAsync(runId);
        }

        await AssertCompletedAsync(scratch, "Hello, Ada!");
    }

    /// <summary>The previous release saved what the browser sent, with yes-or-no values as text and names nobody had declared.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_request_saved_before_the_upgrade_still_runs(bool rcsi)
    {
        await using var scratch = await AuditIsolation.CreateAsync("Apperture_TypedInput", rcsi);
        var now = DateTimeOffset.UtcNow;
        await using (var db = scratch.NewDb())
        {
            db.WorkflowStartRequests.Add(new WorkflowStartRequestEntity
            {
                RunId = "run-1", WorkflowInstanceId = "inst-1", WorkflowDefinitionId = Workflow, ProcedureId = Greet, CreatedAt = now,
                Status = WorkflowLifecycleStatusNames.Requested,
                ParametersJson = """{"name":"Ada","emitDemoPlatformEvent":"false","leftOver":{"a":1}}""",
            });
            db.WorkflowInstances.Add(new WorkflowInstanceEntity { Id = "inst-1", DefinitionId = Workflow, Status = WorkflowLifecycleStatusNames.Requested, CreatedAt = now, UpdatedAt = now });
            db.OperationRuns.Add(new OperationRunEntity { Id = "run-1", WorkflowInstanceId = "inst-1", DefinitionId = Workflow, ProcedureId = Greet, Status = WorkflowLifecycleStatusNames.Requested, CreatedAt = now });
            await db.SaveChangesAsync();
        }

        await RunWorkflowAsync(scratch, "run-1");

        await AssertCompletedAsync(scratch, "HelloWorld workflow completed for Ada.");
    }

    private static Dictionary<string, object?> Body(string json) => JsonSerializer.Deserialize<Dictionary<string, object?>>(json)!;

    private static async Task<IReadOnlyDictionary<string, object?>> CheckAsync(Func<ILaunchInputService, ValueTask<InputCheckResult>> check)
    {
        var result = await check(TestLaunchInputs.For([.. Modules]));
        result.Message.Should().BeEmpty();
        return result.Values;
    }

    /// <summary>A context of its own, as in the worker, so the values are read back from the database.</summary>
    private static async Task RunWorkflowAsync(AuditSqlScratch scratch, string runId)
    {
        await using var db = scratch.NewDb();
        var processor = new WorkflowStartRequestProcessor(
            db, Executor(scratch), new WorkflowDefinitionResolver(Modules), "worker", Options.Create(new WorkflowStartRequestLeaseOptions()),
            procedures: new ProcedureRegistryService(Modules));
        (await processor.TryClaimAsync(runId)).Should().BeTrue();
        await processor.ProcessClaimedAsync(runId);
    }

    private static async Task AssertCompletedAsync(AuditSqlScratch scratch, string summary)
    {
        await using var read = scratch.NewDb();
        var run = await read.OperationRuns.SingleAsync();
        run.FailureSummary.Should().BeNull();
        run.Status.Should().Be(WorkflowLifecycleStatusNames.Completed);
        run.CapturedOutputSummary.Should().Be(summary);
    }

    private static DefaultWorkflowExecutor Executor(AuditSqlScratch scratch)
    {
        var registry = new StepHandlerRegistry();
        new HelloWorldModule().RegisterStepHandlers(registry);
        return new DefaultWorkflowExecutor(new ScratchSlots(scratch.ConnectionString), registry);
    }

    /// <summary>Hello World only opens and closes its Db slot, so any reachable database will do.</summary>
    private sealed class ScratchSlots(string connectionString) : IRuntimeSlotResolver
    {
        public ValueTask<T?> ResolveSlotAsync<T>(string moduleId, string slotName, CancellationToken cancellationToken = default) where T : class =>
            ValueTask.FromResult((IDbConnection)new SqlConnection(connectionString) as T);

        public ValueTask<T?> ResolveSlotAsync<T>(string moduleId, string slotName, string? integrationId, CancellationToken cancellationToken = default) where T : class =>
            ResolveSlotAsync<T>(moduleId, slotName, cancellationToken);
    }
}
