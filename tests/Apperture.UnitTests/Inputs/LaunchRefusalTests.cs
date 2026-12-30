using Apperture.Core.Domain.Procedures;
using System.Text.Json;
using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Services;
using Apperture.Management.Api.Controllers;
using Apperture.Management.Api.Models;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;
using Apperture.UnitTests.Audit;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Sample.FileImport;
using Sample.HelloWorld;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>A launch with bad values is refused before anything asks for a run, at both direct start addresses.</summary>
public sealed class LaunchRefusalTests
{
    private const string Greet = "Sample.HelloWorld.procedures.greet";
    private const string Ping = "Sample.HelloWorld.procedures.opPing";

    public static TheoryData<string?, string, string> BadLaunches() => new()
    {
        { Greet, """{}""", "name is required" },
        { Greet, """{"name":" "}""", "name is required" },
        { Greet, """{"name":5}""", "name must be text" },
        { Greet, """{"name":"Ada","simulateFailure":"perhaps"}""", "must be true or false" },
        { Greet, """{"name":"Ada","failureMode":"loud"}""", "must be one of: inline, withheld" },
        { Greet, """{"name":"Ada","nmae":"x"}""", "'nmae' is not an input" },
    };

    [Theory]
    [MemberData(nameof(BadLaunches))]
    public async Task A_workflow_start_is_refused(string? procedureId, string json, string reason)
    {
        var (result, dispatched) = await StartWorkflowAsync(procedureId, json);

        Error(result).Should().Contain(reason);
        dispatched.Should().BeNull("no run may exist for a refused launch");
    }

    [Theory]
    [InlineData(Ping, """{}""", "message is required")]
    [InlineData(null, """{"message":true}""", "message must be text")]
    [InlineData(null, """{"mesage":"x"}""", "'mesage' is not an input")]
    public async Task An_operation_start_is_refused(string? procedureId, string json, string reason)
    {
        var (result, dispatched) = await StartOperationAsync(procedureId, json);

        Error(result).Should().Contain(reason);
        dispatched.Should().BeNull("no run may exist for a refused launch");
    }

    [Theory]
    [InlineData("no.such.procedure")]
    [InlineData("Sample.HelloWorld.procedures.GREET")]
    [InlineData(Ping)]
    public async Task A_workflow_start_that_names_another_procedure_is_refused(string procedureId)
    {
        var (result, dispatched) = await StartWorkflowAsync(procedureId, """{"name":"Ada"}""");

        Error(result).Should().Contain($"Procedure '{procedureId}' does not start 'Sample.HelloWorld.HelloWorld'");
        dispatched.Should().BeNull();
    }

    [Theory]
    [InlineData("no.such.procedure")]
    [InlineData(Greet)]
    public async Task An_operation_start_that_names_another_procedure_is_refused(string procedureId)
    {
        var (result, dispatched) = await StartOperationAsync(procedureId, """{"message":"hello"}""");

        Error(result).Should().Contain($"Procedure '{procedureId}' does not start 'Sample.HelloWorld.DoWork'");
        dispatched.Should().BeNull();
    }

    [Theory]
    [InlineData("retryMode")]
    [InlineData("RETRYMODE")]
    public async Task A_workflow_start_without_a_procedure_cannot_give_values_that_Apperture_sets(string name)
    {
        var checks = TestLaunchInputs.For(new FileImportModule());

        var forged = await checks.ResolveAsync(
            new LaunchTarget(ProcedureLaunchKind.Workflow, "Sample.FileImport.Import", null), "int-1", Parameters($$"""{"fixtureId":"x","{{name}}":true,"parentOperationItemId":"not-mine"}"""), InputSources.Entered);
        var plain = await checks.ResolveAsync(
            new LaunchTarget(ProcedureLaunchKind.Workflow, "Sample.FileImport.Import", null), "int-1", Parameters("""{"fixtureId":"x"}"""), InputSources.Entered);

        forged.Problems.Select(p => p.Field).Should().BeEquivalentTo([name, "parentOperationItemId"]);
        plain.IsValid.Should().BeTrue("nothing describes the values of such a start, so the others pass as they are");
    }

    [Fact]
    public async Task A_saved_run_whose_procedure_is_gone_can_still_be_repeated()
    {
        var checks = TestLaunchInputs.For(new FileImportModule());

        var target = new LaunchTarget(ProcedureLaunchKind.Workflow, "Sample.FileImport.Import", "a.removed.procedure");
        var saved = Parameters("""{"retryMode":true}""");

        foreach (var check in new[]
        {
            await checks.RepeatAsync(target, saved, new Dictionary<string, string>()),
            await checks.ResolvePlatformStartAsync(target, saved),
        })
        {
            check.IsValid.Should().BeTrue();
            check.Values.Should().ContainKey("retryMode");
        }
    }

    [Fact]
    public async Task A_good_launch_is_passed_on_with_typed_values_and_defaults()
    {
        var (result, dispatched) = await StartWorkflowAsync(Greet, """{"name":"Ada","simulateFailure":"false"}""");

        result.Should().BeOfType<AcceptedResult>();
        dispatched!.Parameters.Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["name"] = "Ada", ["simulateFailure"] = false, ["emitDemoPlatformEvent"] = true });
    }

    [Fact]
    public async Task An_operation_start_without_a_procedure_is_checked_by_the_operation_itself()
    {
        var (result, dispatched) = await StartOperationAsync(null, """{"message":"hello"}""");

        result.Should().BeOfType<AcceptedResult>();
        dispatched!.Parameters.Should().BeEquivalentTo(new Dictionary<string, object?> { ["message"] = "hello" });
    }

    [Theory]
    [InlineData("[1]", false)]
    [InlineData("\"text\"", false)]
    [InlineData("null", true)]
    [InlineData("{}", true)]
    public void A_procedure_launch_takes_its_values_as_an_object(string json, bool accepted) =>
        IntegrationProcedureLaunchBody.TryReadParameters(JsonSerializer.Deserialize<JsonElement>(json), out _).Should().Be(accepted);

    private static string Error(IActionResult result) =>
        JsonSerializer.Serialize(result.Should().BeOfType<BadRequestObjectResult>().Which.Value, new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });

    private static Dictionary<string, object?> Parameters(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, object?>>(json)!;

    private static async Task<(ActionResult Result, StartWorkflowRequest? Dispatched)> StartWorkflowAsync(string? procedureId, string json)
    {
        StartWorkflowRequest? dispatched = null;
        var dispatch = new Mock<IWorkflowStartDispatchService>();
        dispatch.Setup(x => x.StartAsync(It.IsAny<StartWorkflowRequest>(), It.IsAny<CancellationToken>()))
            .Callback<StartWorkflowRequest, CancellationToken>((r, _) => dispatched = r)
            .ReturnsAsync(new WorkflowStartDispatchResult(
                new OperationRunId("run-1"), new WorkflowInstanceId("inst-1"), new WorkflowDefinitionId("Sample.HelloWorld.HelloWorld"), "requested"));
        var controller = new WorkflowsController(
            Mock.Of<IWorkflowStartAuthorizationService>(),
            TestLaunchInputs.For(new HelloWorldModule()),
            TestExecutionStarts.Create(workflows: dispatch.Object));

        var result = await controller.Start(
            "Sample.HelloWorld.HelloWorld",
            new StartWorkflowRequestBody { IntegrationId = "int-1", ProcedureId = procedureId, Parameters = Parameters(json) },
            CancellationToken.None);
        return (result, dispatched);
    }

    private static async Task<(ActionResult Result, StartOperationRequest? Dispatched)> StartOperationAsync(string? procedureId, string json)
    {
        StartOperationRequest? dispatched = null;
        var dispatch = new Mock<IOperationStartDispatchService>();
        dispatch.Setup(x => x.StartAsync(It.IsAny<StartOperationRequest>(), It.IsAny<CancellationToken>()))
            .Callback<StartOperationRequest, CancellationToken>((r, _) => dispatched = r)
            .ReturnsAsync(new OperationStartDispatchResult(
                new OperationRunId("run-1"), new OperationInstanceId("inst-1"), new Apperture.Core.Domain.Operations.OperationId("Sample.HelloWorld.DoWork"), "requested"));
        var controller = new OperationsController(
            Mock.Of<IOperationDefinitionQueryService>(),
            Mock.Of<IOperationStartAuthorizationService>(),
            TestLaunchInputs.For(new HelloWorldModule()),
            TestExecutionStarts.Create(operations: dispatch.Object),
            Mock.Of<IRunQueryService>());

        var result = await controller.Start(
            "Sample.HelloWorld.DoWork",
            new StartOperationRequestBody { IntegrationId = "int-1", ProcedureId = procedureId, Parameters = Parameters(json) },
            CancellationToken.None);
        return (result, dispatched);
    }
}
