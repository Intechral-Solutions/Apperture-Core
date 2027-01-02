using System.Text.Json;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Procedures;
using Apperture.Core.Domain.Workflow;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Engine;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Apperture.UnitTests.Runtime;

/// <summary>A step receives the values of a saved request in their declared types, whether a workflow or an operation runs it.</summary>
public sealed class TypedLaunchInputProcessorTests
{
    private const string ModuleId = "Test.Module";
    private const string ProcedureId = "Test.Module.procedures.run";

    private static readonly InputSpecification Everything = new("test", 1,
    [
        new InputField { Name = "text", Type = InputType.Text, Required = true },
        new InputField { Name = "whole", Type = InputType.WholeNumber },
        new InputField { Name = "exact", Type = InputType.Decimal },
        new InputField { Name = "flag", Type = InputType.YesNo },
        new InputField { Name = "day", Type = InputType.Date },
        new InputField { Name = "start", Type = InputType.Time },
        new InputField { Name = "moment", Type = InputType.DateTime },
        new InputField { Name = "wait", Type = InputType.Duration },
        new InputField { Name = "region", Type = InputType.Choice, Choices = [new InputChoice("North"), new InputChoice("South")] },
        new InputField { Name = "budget", Type = InputType.Money, Currency = "USD", Decimals = 2 },
        new InputField { Name = "days", Type = InputType.List, ItemType = InputType.Date },
        new InputField { Name = "lines", Type = InputType.Rows, Columns = [new InputField { Name = "account", Type = InputType.Text }, new InputField { Name = "wait", Type = InputType.Duration }] },
        new InputField { Name = "batch", Type = InputType.WholeNumber, Default = 50L },
    ]);

    private static readonly Dictionary<string, object?> Values = new()
    {
        ["text"] = " Ada ",
        ["whole"] = 9007199254740993L,
        ["exact"] = 12345678901234567890.123456789m,
        ["flag"] = true,
        ["day"] = new DateOnly(2026, 1, 31),
        ["start"] = new TimeOnly(14, 30),
        ["moment"] = new DateTimeOffset(2026, 1, 31, 14, 30, 0, TimeSpan.FromHours(2)),
        ["wait"] = TimeSpan.FromMinutes(90),
        ["region"] = "South",
        ["budget"] = 12.50m,
        ["days"] = new InputList([new DateOnly(2026, 1, 31), new DateOnly(2026, 2, 1)]),
        ["lines"] = new InputList([new InputRow(new Dictionary<string, object?> { ["account"] = "A-1", ["wait"] = TimeSpan.FromMinutes(5) })]),
    };

    [Theory]
    [InlineData(ProcedureLaunchKind.Workflow)]
    [InlineData(ProcedureLaunchKind.Operation)]
    public async Task Every_type_reaches_the_step_unchanged(ProcedureLaunchKind kind)
    {
        var accepted = Everything.Check(Values, InputCheckOptions.Launch).Values;

        var (run, received) = await RunAsync(kind, JsonSerializer.Serialize(accepted), Everything);

        run.Status.Should().Be(WorkflowLifecycleStatusNames.Completed);
        foreach (var (name, value) in Values)
            received![name].Should().BeOfType(value!.GetType(), name).And.Be(value, name);
        received!["batch"].Should().Be(50L, "the default was saved with the request");
    }

    /// <summary>Requests saved by the previous release hold what the browser sent: numbers and yes-or-no values partly as text.</summary>
    [Theory]
    [InlineData(ProcedureLaunchKind.Workflow)]
    [InlineData(ProcedureLaunchKind.Operation)]
    public async Task A_request_saved_before_the_upgrade_still_runs(ProcedureLaunchKind kind)
    {
        const string saved = """{"text":"Ada","whole":"12","flag":"true","exact":0.5,"region":"south","removedSince":{"a":1}}""";

        var (run, received) = await RunAsync(kind, saved, Everything);

        run.Status.Should().Be(WorkflowLifecycleStatusNames.Completed);
        received!["whole"].Should().Be(12L);
        received["flag"].Should().Be(true);
        received["exact"].Should().Be(0.5m);
        received["region"].Should().Be("South");
        received["batch"].Should().Be(50L, "an input added since takes its default");
        received.Should().NotContainKey("removedSince");
    }

    [Theory]
    [InlineData(ProcedureLaunchKind.Workflow)]
    [InlineData(ProcedureLaunchKind.Operation)]
    public async Task A_run_without_saved_values_starts_as_schedules_need(ProcedureLaunchKind kind)
    {
        var (run, received) = await RunAsync(kind, null, Everything);

        run.Status.Should().Be(WorkflowLifecycleStatusNames.Completed);
        received!["batch"].Should().Be(50L);
        received.Should().NotContainKey("text");
    }

    [Theory]
    [InlineData(ProcedureLaunchKind.Workflow)]
    [InlineData(ProcedureLaunchKind.Operation)]
    public async Task Without_a_description_values_keep_their_natural_types(ProcedureLaunchKind kind)
    {
        var (run, received) = await RunAsync(kind, """{"name":"Ada","count":3,"ok":true}""", null);

        run.Status.Should().Be(WorkflowLifecycleStatusNames.Completed);
        received!["name"].Should().Be("Ada");
        received["count"].Should().Be(3L);
        received["ok"].Should().Be(true);
    }

    [Theory]
    [InlineData(ProcedureLaunchKind.Workflow)]
    [InlineData(ProcedureLaunchKind.Operation)]
    public async Task A_saved_value_that_cannot_be_read_fails_the_run_and_names_the_input(ProcedureLaunchKind kind)
    {
        var (run, received) = await RunAsync(kind, """{"text":"Ada","whole":"many","day":"soon"}""", Everything);

        run.Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        run.FailureSummary.Should().Contain("inputs could not be read").And.Contain("whole must be a whole number").And.Contain("day must be written as");
        received.Should().BeNull("no step may run with values it cannot trust");
    }

    [Fact]
    public async Task An_operation_started_without_a_procedure_uses_its_own_description()
    {
        var own = new InputSpecification("own", 1, [new InputField { Name = "count", Type = InputType.WholeNumber }]);

        var (_, received) = await RunAsync(ProcedureLaunchKind.Operation, """{"count":"7"}""", null, operationInputs: own, procedureId: null);

        received!["count"].Should().Be(7L);
    }

    /// <summary>A step that did not begin was not interrupted, so nobody has to decide about it.</summary>
    [Fact]
    public async Task An_operation_whose_worker_stops_while_reading_the_inputs_has_not_begun_its_step()
    {
        await using var db = new AppertureDbContext(
            new DbContextOptionsBuilder<AppertureDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
        var now = DateTimeOffset.UtcNow;
        const string requested = WorkflowLifecycleStatusNames.Requested;
        db.OperationRuns.Add(new OperationRunEntity { Id = "run-1", WorkflowInstanceId = "inst-1", DefinitionId = "Test.Target", Status = requested, CreatedAt = now });
        db.OperationInstances.Add(new OperationInstanceEntity { Id = "inst-1", DefinitionId = "Test.Target", Status = requested, CreatedAt = now, UpdatedAt = now });
        db.OperationStartRequests.Add(new OperationStartRequestEntity
        {
            RunId = "run-1", OperationInstanceId = "inst-1", OperationDefinitionId = "Test.Target", CreatedAt = now, Status = requested, ProcedureId = ProcedureId,
        });
        await db.SaveChangesAsync();
        using var stopping = new CancellationTokenSource();
        var procedures = new Mock<IProcedureRegistryService>();
        procedures.Setup(x => x.GetProcedureAsync(ProcedureId, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                stopping.Cancel();
                throw new OperationCanceledException(stopping.Token);
            });
        var definition = new OperationDefinition(new OperationId("Test.Target"), "Act", ModuleId, OperationCategory.Command, null, []);
        var operations = new Mock<IOperationRegistryService>();
        operations.Setup(x => x.GetOperationAsync(definition.Id, It.IsAny<CancellationToken>())).ReturnsAsync(definition);
        var processor = new OperationStartRequestProcessor(
            db, Mock.Of<IWorkflowExecutor>(), operations.Object, "worker", Options.Create(new OperationStartRequestLeaseOptions()), procedures: procedures.Object);
        (await processor.TryClaimAsync("run-1")).Should().BeTrue();

        var process = () => processor.ProcessClaimedAsync("run-1", stopping.Token);

        await process.Should().ThrowAsync<OperationCanceledException>();
        (await db.OperationStepInstances.CountAsync()).Should().Be(0);
    }

    private static async Task<(OperationRunEntity Run, IReadOnlyDictionary<string, object?>? Received)> RunAsync(
        ProcedureLaunchKind kind,
        string? savedJson,
        InputSpecification? procedureInputs,
        InputSpecification? operationInputs = null,
        string? procedureId = ProcedureId)
    {
        await using var db = new AppertureDbContext(
            new DbContextOptionsBuilder<AppertureDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
        var now = DateTimeOffset.UtcNow;
        const string requested = WorkflowLifecycleStatusNames.Requested;
        db.OperationRuns.Add(new OperationRunEntity { Id = "run-1", WorkflowInstanceId = "inst-1", DefinitionId = "Test.Target", Status = requested, CreatedAt = now });

        var step = new RecordingStep();
        var handlers = new StepHandlerRegistry();
        handlers.Register(ModuleId, "Act", step);
        var executor = new DefaultWorkflowExecutor(Mock.Of<IRuntimeSlotResolver>(), handlers);
        var procedures = new Mock<IProcedureRegistryService>();
        procedures.Setup(x => x.GetProcedureAsync(ProcedureId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcedureDefinition(ProcedureId, ModuleId, "Run", null, null, kind, "Test.Target", procedureInputs, null));

        if (kind == ProcedureLaunchKind.Workflow)
        {
            db.WorkflowInstances.Add(new WorkflowInstanceEntity { Id = "inst-1", DefinitionId = "Test.Target", Status = requested, CreatedAt = now, UpdatedAt = now });
            db.WorkflowStartRequests.Add(new WorkflowStartRequestEntity
            {
                RunId = "run-1", WorkflowInstanceId = "inst-1", WorkflowDefinitionId = "Test.Target", CreatedAt = now, Status = requested,
                ParametersJson = savedJson, ProcedureId = procedureId,
            });
            await db.SaveChangesAsync();
            var definition = new WorkflowDefinition(new WorkflowDefinitionId("Test.Target"), "Target", ModuleId, ["Act"]);
            var definitions = new Mock<IWorkflowDefinitionResolver>();
            definitions.Setup(x => x.GetByIdAsync(definition.Id, It.IsAny<CancellationToken>())).ReturnsAsync(definition);
            var processor = new WorkflowStartRequestProcessor(
                db, executor, definitions.Object, "worker", Options.Create(new WorkflowStartRequestLeaseOptions()), procedures: procedures.Object);
            (await processor.TryClaimAsync("run-1")).Should().BeTrue();
            await processor.ProcessClaimedAsync("run-1");
        }
        else
        {
            db.OperationInstances.Add(new OperationInstanceEntity { Id = "inst-1", DefinitionId = "Test.Target", Status = requested, CreatedAt = now, UpdatedAt = now });
            db.OperationStartRequests.Add(new OperationStartRequestEntity
            {
                RunId = "run-1", OperationInstanceId = "inst-1", OperationDefinitionId = "Test.Target", CreatedAt = now, Status = requested,
                ParametersJson = savedJson, ProcedureId = procedureId,
            });
            await db.SaveChangesAsync();
            var definition = new OperationDefinition(new OperationId("Test.Target"), "Act", ModuleId, OperationCategory.Command, operationInputs, []);
            var operations = new Mock<IOperationRegistryService>();
            operations.Setup(x => x.GetOperationAsync(definition.Id, It.IsAny<CancellationToken>())).ReturnsAsync(definition);
            var processor = new OperationStartRequestProcessor(
                db, executor, operations.Object, "worker", Options.Create(new OperationStartRequestLeaseOptions()), procedures: procedures.Object);
            (await processor.TryClaimAsync("run-1")).Should().BeTrue();
            await processor.ProcessClaimedAsync("run-1");
        }

        return (await db.OperationRuns.SingleAsync(), step.Received);
    }

    private sealed class RecordingStep : IStepHandler
    {
        public IReadOnlyDictionary<string, object?>? Received { get; private set; }

        public ValueTask<object?> ExecuteAsync(
            IStepExecutionContext context, IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken = default)
        {
            Received = parameters;
            return ValueTask.FromResult<object?>(null);
        }
    }
}
