using Apperture.Core.Application.Audit;
using Apperture.Core.Application.Integration;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Integration;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Procedures;
using Apperture.Core.Domain.Workflow;
using Apperture.ControlPlane.Security;
using Apperture.ModuleSdk.Abstractions;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel;
using Apperture.UnitTests.Audit;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Moq;
using Xunit;
using DomainIntegration = Apperture.Core.Domain.Integration.Integration;

namespace Apperture.UnitTests.Procedures;

public sealed class IntegrationProcedureServiceTests
{
    private const string IntegrationKey = "integtestprocedure000001";
    private const string ProcedureId = "Sample.HelloWorld.procedures.greet";
    private const string ModuleId = "Sample.HelloWorld";

    [Fact]
    public async Task LaunchAsync_WhenIntegrationMissing_ReturnsIntegrationNotFound()
    {
        var integrations = new Mock<IIntegrationManagementService>();
        integrations
            .Setup(s => s.GetIntegrationAsync(It.IsAny<IntegrationId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainIntegration?)null);

        var sut = CreateSut(integrations.Object);
        var outcome = await sut.LaunchAsync(
            IntegrationKey,
            ProcedureId,
            new IntegrationProcedureLaunchRequest(null, null, null));

        var failed = outcome.Should().BeOfType<IntegrationProcedureLaunchOutcome.Failed>().Subject;
        failed.Code.Should().Be(IntegrationProcedureLaunchErrorCode.IntegrationNotFound);
    }

    [Fact]
    public async Task LaunchAsync_WhenRequiredParameterMissing_ReturnsInvalidParameters()
    {
        var integration = new DomainIntegration(
            new IntegrationId(IntegrationKey),
            "Test",
            ModuleId,
            null,
            IntegrationState.Active,
            null,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var integrations = new Mock<IIntegrationManagementService>();
        integrations
            .Setup(s => s.GetIntegrationAsync(It.IsAny<IntegrationId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(integration);

        var readiness = new Mock<IIntegrationReadinessService>();
        SetupProcedureReadiness(
            readiness,
            new IntegrationReadinessProjection(IntegrationKey, ModuleId, true, 0, 0, Array.Empty<IntegrationReadinessIssue>()));

        var procedure = new ProcedureDefinition(
            ProcedureId,
            ModuleId,
            "Greet",
            null,
            null,
            ProcedureLaunchKind.Workflow,
            "Sample.HelloWorld.HelloWorld",
            new InputSpecification("test", 1, [new InputField { Name = "name", Type = InputType.Text, Required = true }]),
            null);

        var procedures = new Mock<IProcedureRegistryService>();
        procedures.Setup(s => s.GetProcedureAsync(ProcedureId, It.IsAny<CancellationToken>())).ReturnsAsync(procedure);

        var workflowDefinitions = new Mock<IWorkflowDefinitionResolver>();
        workflowDefinitions
            .Setup(s => s.GetByIdAsync(It.IsAny<WorkflowDefinitionId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new WorkflowDefinition(
                    new WorkflowDefinitionId("Sample.HelloWorld.HelloWorld"),
                    "HelloWorld",
                    ModuleId,
                    Array.Empty<string>(),
                    WorkflowCategory.Command,
                    null));

        var principal = new Mock<IPrincipalContext>();
        principal.Setup(s => s.GetCurrentActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HumanActor(new ActorId("a1"), "a1", isBreakGlassSession: false));

        var permissionEvaluator = new Mock<IExecutablePermissionEvaluator>();
        permissionEvaluator
            .Setup(s => s.EvaluateAllAsync(It.IsAny<IActor>(), It.IsAny<IReadOnlyList<PermissionDescriptor>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var workflowStartAuth = new Mock<IWorkflowStartAuthorizationService>();
        workflowStartAuth
            .Setup(s => s.EnsureCanStartWorkflowAsync(It.IsAny<WorkflowDefinitionId>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        var sut = CreateSut(
            integrations.Object,
            readiness.Object,
            procedures.Object,
            workflowDefinitions.Object,
            principal.Object,
            permissionEvaluator.Object,
            workflowStartAuth.Object);

        var outcome = await sut.LaunchAsync(
            IntegrationKey,
            ProcedureId,
            new IntegrationProcedureLaunchRequest(new Dictionary<string, object?>(), null, null));

        var failed = outcome.Should().BeOfType<IntegrationProcedureLaunchOutcome.Failed>().Subject;
        failed.Code.Should().Be(IntegrationProcedureLaunchErrorCode.InvalidParameters);
    }

    [Fact]
    public async Task LaunchAsync_WhenIntegrationInactive_ReturnsIntegrationInactive()
    {
        var integration = new DomainIntegration(
            new IntegrationId(IntegrationKey),
            "Test",
            ModuleId,
            null,
            IntegrationState.Inactive,
            null,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var integrations = new Mock<IIntegrationManagementService>();
        integrations.Setup(s => s.GetIntegrationAsync(It.IsAny<IntegrationId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(integration);

        var readiness = new Mock<IIntegrationReadinessService>();
        SetupProcedureReadiness(readiness, new IntegrationReadinessProjection(
                IntegrationKey,
                ModuleId,
                false,
                1,
                0,
                [new IntegrationReadinessIssue(
                    IntegrationReadinessIssueCodes.IntegrationNotActive,
                    "inactive",
                    null,
                    null,
                    null,
                    IntegrationReadinessIssueSeverity.Blocking.ToString())]));

        var sut = CreateSut(integrations.Object, readiness.Object);
        var outcome = await sut.LaunchAsync(IntegrationKey, ProcedureId, new IntegrationProcedureLaunchRequest(null, null, null));
        var failed = outcome.Should().BeOfType<IntegrationProcedureLaunchOutcome.Failed>().Subject;
        failed.Code.Should().Be(IntegrationProcedureLaunchErrorCode.IntegrationInactive);
    }

    [Fact]
    public async Task LaunchAsync_WhenBlockingReadinessIssuesExist_ReturnsIntegrationHardBlocked()
    {
        var integration = new DomainIntegration(
            new IntegrationId(IntegrationKey),
            "Test",
            ModuleId,
            null,
            IntegrationState.Active,
            null,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var integrations = new Mock<IIntegrationManagementService>();
        integrations.Setup(s => s.GetIntegrationAsync(It.IsAny<IntegrationId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(integration);

        var readiness = new Mock<IIntegrationReadinessService>();
        SetupProcedureReadiness(readiness, new IntegrationReadinessProjection(
                IntegrationKey,
                ModuleId,
                false,
                1,
                1,
                [new IntegrationReadinessIssue(
                    IntegrationReadinessIssueCodes.MissingSlotBinding,
                    "missing binding",
                    "Db",
                    null,
                    null,
                    IntegrationReadinessIssueSeverity.Blocking.ToString())]));

        var sut = CreateSut(integrations.Object, readiness.Object);
        var outcome = await sut.LaunchAsync(IntegrationKey, ProcedureId, new IntegrationProcedureLaunchRequest(null, null, null));
        var failed = outcome.Should().BeOfType<IntegrationProcedureLaunchOutcome.Failed>().Subject;
        failed.Code.Should().Be(IntegrationProcedureLaunchErrorCode.IntegrationHardBlocked);
    }

    [Fact]
    public async Task LaunchAsync_WhenOnlyAdvisoryIssuesExist_DoesNotBlockOnReadiness()
    {
        var integration = new DomainIntegration(
            new IntegrationId(IntegrationKey),
            "Test",
            ModuleId,
            null,
            IntegrationState.Active,
            null,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var integrations = new Mock<IIntegrationManagementService>();
        integrations.Setup(s => s.GetIntegrationAsync(It.IsAny<IntegrationId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(integration);

        var readiness = new Mock<IIntegrationReadinessService>();
        SetupProcedureReadiness(readiness, new IntegrationReadinessProjection(
                IntegrationKey,
                ModuleId,
                true,
                0,
                1,
                [new IntegrationReadinessIssue(
                    IntegrationReadinessIssueCodes.ConnectionVerificationFailed,
                    "advisory",
                    null,
                    null,
                    null,
                    IntegrationReadinessIssueSeverity.Advisory.ToString())]));

        var procedures = new Mock<IProcedureRegistryService>();
        procedures.Setup(s => s.GetProcedureAsync(ProcedureId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProcedureDefinition?)null);

        var sut = CreateSut(integrations.Object, readiness.Object, procedures.Object);
        var outcome = await sut.LaunchAsync(IntegrationKey, ProcedureId, new IntegrationProcedureLaunchRequest(null, null, null));
        var failed = outcome.Should().BeOfType<IntegrationProcedureLaunchOutcome.Failed>().Subject;
        failed.Code.Should().Be(IntegrationProcedureLaunchErrorCode.ProcedureNotFound);
    }

    [Fact]
    public async Task LaunchAsync_OperationProcedure_PassesIntegrationAndProcedureProvenanceToDispatch()
    {
        var integration = new DomainIntegration(
            new IntegrationId(IntegrationKey),
            "Test",
            ModuleId,
            null,
            IntegrationState.Active,
            null,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var integrations = new Mock<IIntegrationManagementService>();
        integrations.Setup(s => s.GetIntegrationAsync(It.IsAny<IntegrationId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(integration);

        var readiness = new Mock<IIntegrationReadinessService>();
        SetupProcedureReadiness(readiness, new IntegrationReadinessProjection(IntegrationKey, ModuleId, true, 0, 0, Array.Empty<IntegrationReadinessIssue>()));

        var procedure = new ProcedureDefinition(
            "Sample.HelloWorld.procedures.opPing",
            ModuleId,
            "Ping",
            null,
            null,
            ProcedureLaunchKind.Operation,
            "Sample.HelloWorld.DoWork",
            null,
            null);

        var procedures = new Mock<IProcedureRegistryService>();
        procedures.Setup(s => s.GetProcedureAsync(procedure.Id, It.IsAny<CancellationToken>())).ReturnsAsync(procedure);
        procedures.Setup(s => s.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([procedure]);

        var operations = new Mock<IOperationRegistryService>();
        operations.Setup(s => s.GetOperationAsync(It.IsAny<Apperture.Core.Domain.Operations.OperationId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OperationDefinition(
                new Apperture.Core.Domain.Operations.OperationId("Sample.HelloWorld.DoWork"),
                "DoWork",
                ModuleId,
                OperationCategory.Command,
                null,
                Array.Empty<PermissionDescriptor>()));

        var operationStartAuth = new Mock<IOperationStartAuthorizationService>();
        operationStartAuth.Setup(s => s.EnsureCanStartOperationAsync(It.IsAny<Apperture.Core.Domain.Operations.OperationId>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        StartOperationRequest? captured = null;
        var operationDispatch = new Mock<IOperationStartDispatchService>();
        operationDispatch.Setup(s => s.StartAsync(It.IsAny<StartOperationRequest>(), It.IsAny<CancellationToken>()))
            .Callback<StartOperationRequest, CancellationToken>((request, _) => captured = request)
            .ReturnsAsync(new OperationStartDispatchResult(
                new OperationRunId("run-op"),
                new OperationInstanceId("op-inst"),
                new Apperture.Core.Domain.Operations.OperationId("Sample.HelloWorld.DoWork"),
                "requested"));

        var unit = new RecordingAuditedUnitOfWork();
        var sut = new IntegrationProcedureService(
            integrations.Object,
            readiness.Object,
            procedures.Object,
            Mock.Of<IWorkflowDefinitionResolver>(),
            operations.Object,
            new ProcedureStartAuthorizationService(
                Mock.Of<IPrincipalContext>(), Mock.Of<IExecutablePermissionEvaluator>(), Mock.Of<IWorkflowStartAuthorizationService>(), operationStartAuth.Object),
            TestExecutionStarts.Create(operations: operationDispatch.Object, unit: unit),
            new LaunchInputService(procedures.Object, operations.Object, new SavedTestSettings()));

        var outcome = await sut.LaunchAsync(
            IntegrationKey,
            procedure.Id,
            new IntegrationProcedureLaunchRequest(
                new Dictionary<string, object?> { ["message"] = "secret-looking value" },
                null,
                null));

        outcome.Should().BeOfType<IntegrationProcedureLaunchOutcome.Succeeded>();
        captured.Should().NotBeNull();
        captured!.IntegrationId.Should().Be(IntegrationKey);
        captured.ProcedureId.Should().Be(procedure.Id);

        // The start request names the requester the audited unit resolved, and the launch is recorded with parameter
        // names only: the value the operator supplied never reaches the audit row.
        captured.RequestedBy.Should().Be(unit.CurrentPrincipalActor.RecordedValue);
        var recorded = unit.Single(AuditActionNames.OperationStartRequested);
        recorded.Target!.Type.Should().Be(AuditTargetTypes.OperationRun);
        recorded.Target.Id.Should().Be("run-op");
        recorded.Fields["launch"].Should().Be("procedure");
        recorded.Fields["procedureId"].Should().Be(procedure.Id);
        recorded.Fields["integrationId"].Should().Be(IntegrationKey);
        recorded.Fields["parameterCount"].Should().Be(1);
        ((IReadOnlyList<string>)recorded.Fields["parameterNames"]!).Should().Equal("message");
        System.Text.Json.JsonSerializer.Serialize(recorded.Fields).Should().NotContain("secret-looking value");
    }

    [Theory]
    [InlineData("""{"message":5}""", "message must be text")]
    [InlineData("""{"message":" "}""", "message is required")]
    [InlineData("""{"message":"hi","successMode":"loud"}""", "must be one of: withheld")]
    [InlineData("""{"message":"hi","mesage":"x"}""", "'mesage' is not an input")]
    public async Task LaunchAsync_WithBadValues_IsRefusedBeforeAnythingIsStarted(string json, string reason)
    {
        var (outcome, dispatched) = await LaunchPingAsync(json);

        var failed = outcome.Should().BeOfType<IntegrationProcedureLaunchOutcome.Failed>().Subject;
        failed.Code.Should().Be(IntegrationProcedureLaunchErrorCode.InvalidParameters);
        failed.Message.Should().Contain(reason);
        dispatched.Should().BeNull("no run may exist for a refused launch");
    }

    [Fact]
    public async Task LaunchAsync_PassesOnTheValuesAsRead()
    {
        var (outcome, dispatched) = await LaunchPingAsync("""{"message":"hi","name":null,"successMode":"WITHHELD"}""");

        outcome.Should().BeOfType<IntegrationProcedureLaunchOutcome.Succeeded>();
        dispatched!.Parameters.Should().BeEquivalentTo(new Dictionary<string, object?> { ["message"] = "hi", ["successMode"] = "withheld" });
    }

    [Theory]
    [InlineData("""{}""", "count is required")]
    [InlineData("""{"count":"many"}""", "count must be a whole number")]
    [InlineData("""{"count":99}""", "count must be 9 or less")]
    [InlineData("""{"count":1,"cuont":1}""", "'cuont' is not an input")]
    [InlineData("""{"count":1,"retryOf":"x"}""", "'retryOf' is set by Apperture")]
    public async Task A_procedure_without_inputs_uses_those_of_its_operation(string json, string reason)
    {
        var (sut, dispatched) = CreateOverModule(new OperationInputsModule());

        var detail = await sut.GetProcedureAsync(IntegrationKey, OperationInputsModule.ProcedureId);
        var outcome = await sut.LaunchAsync(IntegrationKey, OperationInputsModule.ProcedureId, new IntegrationProcedureLaunchRequest(Values(json), null, null));

        detail!.ParameterFields.Select(f => f.Key).Should().Equal("count");
        outcome.Should().BeOfType<IntegrationProcedureLaunchOutcome.Failed>().Which.Message.Should().Contain(reason);
        dispatched().Should().BeNull("no run may exist for a refused launch");
    }

    private static Dictionary<string, object?>? Values(string json) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object?>>(json);

    /// <summary>Launches the shipped Operation ping procedure with values as they arrive in a request.</summary>
    private static async Task<(IntegrationProcedureLaunchOutcome Outcome, StartOperationRequest? Dispatched)> LaunchPingAsync(string json)
    {
        var (sut, dispatched) = CreateOverModule(new global::Sample.HelloWorld.HelloWorldModule());
        var outcome = await sut.LaunchAsync(
            IntegrationKey, "Sample.HelloWorld.procedures.opPing", new IntegrationProcedureLaunchRequest(Values(json), null, null));
        return (outcome, dispatched());
    }

    private static (IntegrationProcedureService Sut, Func<StartOperationRequest?> Dispatched) CreateOverModule(IModule module)
    {
        var moduleId = module.GetManifest().Id;
        var now = DateTimeOffset.UtcNow;
        var integrations = new Mock<IIntegrationManagementService>();
        integrations.Setup(s => s.GetIntegrationAsync(It.IsAny<IntegrationId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DomainIntegration(new IntegrationId(IntegrationKey), "Test", moduleId, null, IntegrationState.Active, null, now, now));
        var readiness = new Mock<IIntegrationReadinessService>();
        SetupProcedureReadiness(readiness, new IntegrationReadinessProjection(IntegrationKey, moduleId, true, 0, 0, Array.Empty<IntegrationReadinessIssue>()));

        StartOperationRequest? dispatched = null;
        var dispatch = new Mock<IOperationStartDispatchService>();
        dispatch.Setup(s => s.StartAsync(It.IsAny<StartOperationRequest>(), It.IsAny<CancellationToken>()))
            .Callback<StartOperationRequest, CancellationToken>((request, _) => dispatched = request)
            .ReturnsAsync(new OperationStartDispatchResult(
                new OperationRunId("run-op"),
                new OperationInstanceId("op-inst"),
                new Apperture.Core.Domain.Operations.OperationId("Sample.HelloWorld.DoWork"),
                "requested"));

        IModule[] modules = [module];
        var sut = new IntegrationProcedureService(
            integrations.Object,
            readiness.Object,
            new ProcedureRegistryService(modules),
            Mock.Of<IWorkflowDefinitionResolver>(),
            new OperationRegistryService(modules),
            new ProcedureStartAuthorizationService(
                Mock.Of<IPrincipalContext>(), Mock.Of<IExecutablePermissionEvaluator>(), Mock.Of<IWorkflowStartAuthorizationService>(), Mock.Of<IOperationStartAuthorizationService>()),
            TestExecutionStarts.Create(operations: dispatch.Object),
            TestLaunchInputs.For(modules));

        return (sut, () => dispatched);
    }

    /// <summary>The procedure declares nothing itself; its operation does.</summary>
    private sealed class OperationInputsModule : Apperture.ModuleSdk.ModuleBase, IOperationDefinitionProvider
    {
        public const string ProcedureId = "Test.Inputs.procedures.run";

        public override ModuleManifest GetManifest() => new("Test.Inputs", "Test inputs", "1.0.0", "Test")
        {
            Procedures = [new ModuleProcedureDeclaration(ProcedureId, "Run", null, null, ProcedureLaunchKind.Operation, "Test.Inputs.Act", null)],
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
            yield return new OperationDefinition(
                new Apperture.Core.Domain.Operations.OperationId("Test.Inputs.Act"), "Act", "Test.Inputs", OperationCategory.Command,
                new InputSpecification("test", 1,
                [
                    new InputField { Name = "count", Type = InputType.WholeNumber, Required = true, Max = 9L },
                    new InputField { Name = "retryOf", Type = InputType.Text, PlatformSupplied = true },
                ]),
                []);
        }
    }

    private static void SetupProcedureReadiness(
        Mock<IIntegrationReadinessService> readiness,
        IntegrationReadinessProjection projection)
    {
        readiness
            .Setup(s => s.GetProcedureReadinessAsync(It.IsAny<IntegrationId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(projection);
    }

    private static IntegrationProcedureService CreateSut(
        IIntegrationManagementService integrations,
        IIntegrationReadinessService? readiness = null,
        IProcedureRegistryService? procedures = null,
        IWorkflowDefinitionResolver? workflowDefinitions = null,
        IPrincipalContext? principal = null,
        IExecutablePermissionEvaluator? permissionEvaluator = null,
        IWorkflowStartAuthorizationService? workflowStartAuth = null) =>
        new(
            integrations,
            readiness ?? Mock.Of<IIntegrationReadinessService>(),
            procedures ?? Mock.Of<IProcedureRegistryService>(),
            workflowDefinitions ?? Mock.Of<IWorkflowDefinitionResolver>(),
            Mock.Of<IOperationRegistryService>(),
            new ProcedureStartAuthorizationService(
                principal ?? Mock.Of<IPrincipalContext>(),
                permissionEvaluator ?? Mock.Of<IExecutablePermissionEvaluator>(),
                workflowStartAuth ?? Mock.Of<IWorkflowStartAuthorizationService>(),
                Mock.Of<IOperationStartAuthorizationService>()),
            TestExecutionStarts.Create(
                Mock.Of<IWorkflowStartDispatchService>(),
                Mock.Of<IOperationStartDispatchService>()),
            new LaunchInputService(procedures ?? Mock.Of<IProcedureRegistryService>(), Mock.Of<IOperationRegistryService>(), new SavedTestSettings()));
}
