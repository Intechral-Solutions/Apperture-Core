using Apperture.Core.Domain.Procedures;
using System.Data;
using System.Text.Json;
using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Workflow;
using Apperture.IntegrationTests.Audit;
using Apperture.ModuleSdk;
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

    /// <summary>Lists, rows, money and addresses from the launch to the step, with a module that is made up here.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rows_and_lists_typed_for_an_operation_reach_its_step(bool rcsi)
    {
        await using var scratch = await AuditIsolation.CreateAsync("Apperture_TypedInput", rcsi);
        IModule[] modules = [new RefundModule()];
        string runId;
        await using (var db = scratch.NewDb())
        {
            var checkedValues = await TestLaunchInputs.For([.. modules]).ResolveAsync(
                new LaunchTarget(ProcedureLaunchKind.Operation, RefundModule.Operation, RefundModule.Procedure),
                "int-1",
                Body("""{"copyTo":["ada@example.com",""],"days":["friday"],"lines":[{"account":"A-1","amount":"10.25"},{},{"account":"B-2","amount":3}]}"""),
                InputSources.Entered);
            checkedValues.Message.Should().BeEmpty();
            var started = await new OperationStartDispatchService(new OperationRegistryService(modules), db)
                .StartAsync(new StartOperationRequest(RefundModule.Operation, checkedValues.Values, null, null, ProcedureId: RefundModule.Procedure));
            runId = started!.RunId.Value;
        }

        await using (var db = scratch.NewDb())
        {
            var registry = new StepHandlerRegistry();
            new RefundModule().RegisterStepHandlers(registry);
            var processor = new OperationStartRequestProcessor(
                db, new DefaultWorkflowExecutor(new ScratchSlots(scratch.ConnectionString), registry), new OperationRegistryService(modules), "worker",
                Options.Create(new OperationStartRequestLeaseOptions()), procedures: new ProcedureRegistryService(modules));
            (await processor.TryClaimAsync(runId)).Should().BeTrue();
            await processor.ProcessClaimedAsync(runId);
        }

        await AssertCompletedAsync(scratch, "A-1 10.25, B-2 3 to ada@example.com on Friday");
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

    private enum Weekday
    {
        Monday,
        Friday,
    }

    [InputSpec("Test.Refund.run")]
    private sealed class RefundInputs
    {
        public IReadOnlyList<System.Net.Mail.MailAddress>? CopyTo { get; init; }

        public Weekday[]? Days { get; init; }

        [InputItems(5)]
        public required IReadOnlyList<RefundLine> Lines { get; init; }
    }

    private sealed class RefundLine
    {
        public required string Account { get; init; }

        [InputMoney("USD")]
        public required decimal Amount { get; init; }
    }

    private sealed class RefundModule : ModuleBase, IOperationDefinitionProvider, IModuleStepHandlerRegistrar
    {
        public const string Operation = "Test.Refund.Act";
        public const string Procedure = "Test.Refund.procedures.run";
        private const string Id = "Test.Refund";

        private static readonly InputSpecification Inputs = InputSpecification.For<RefundInputs>();

        public override ModuleManifest GetManifest() => new(Id, "Refund", "1.0.0", "Test module")
        {
            Procedures = [new ModuleProcedureDeclaration(Procedure, "Refund", null, null, ProcedureLaunchKind.Operation, Operation, Inputs)],
        };

        public override async IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public async IAsyncEnumerable<OperationDefinition> GetOperationsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new OperationDefinition(new OperationId(Operation), "Refund", Id, OperationCategory.Command, Inputs, []);
        }

        public void RegisterStepHandlers(IStepHandlerRegistry registry) => registry.Register(Id, "Refund", new RefundStep());
    }

    private sealed class RefundStep : IStepHandler
    {
        public ValueTask<object?> ExecuteAsync(IStepExecutionContext context, IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken = default)
        {
            var inputs = parameters.ReadInputs<RefundInputs>();
            var lines = string.Join(", ", inputs.Lines.Select(l => FormattableString.Invariant($"{l.Account} {l.Amount}")));
            return ValueTask.FromResult<object?>(OperatorExecutionResult.SuccessInline(
                new { message = $"{lines} to {string.Join(", ", inputs.CopyTo!.Select(a => a.Address))} on {string.Join(", ", inputs.Days!)}", step = "Refund" }));
        }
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
