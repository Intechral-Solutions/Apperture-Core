using Apperture.Core.Application.Execution;
using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.ModuleSdk.Abstractions.Signals;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Core.Domain.Governance;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Procedures;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;

namespace Sample.HelloWorld;

public sealed class HelloWorldModule : IModule, IModuleStepHandlerRegistrar, IOperationDefinitionProvider, IIntegrationConfigurationContributor
{
    private static readonly WorkflowDefinitionId DefinitionId = new("Sample.HelloWorld.HelloWorld");
    private static readonly OperationId OperationDefId = new("Sample.HelloWorld.DoWork");
    private const string ModuleId = "Sample.HelloWorld";
    internal const string ProcedureGreet = "Sample.HelloWorld.procedures.greet";
    internal const string ProcedurePing = "Sample.HelloWorld.procedures.opPing";

    public ModuleManifest GetManifest() => new(ModuleId, "Hello World", "1.0.0", "Sample workflow: Validate → DoWork → Complete")
    {
        Permissions =
        [
            new ModulePermissionDeclaration(
                "workflow.execute", "WorkflowInstance",
                "Run Hello World workflows",
                "Run the workflows provided by the Hello World module.",
                PermissionSensitivity.Elevated),
            // Allow operation execution for this module's operations.
            new ModulePermissionDeclaration(
                ActionConstants.OperationExecute, ResourceTypeConstants.OperationDefinition,
                "Run Hello World operations",
                "Run the operations provided by the Hello World module.",
                PermissionSensitivity.Elevated)
        ],
        Signals =
        [
            new ModuleSignalDeclaration(
                "demo.completed",
                "Demo completed",
                "Emitted when the HelloWorld Complete step runs (disable per-run with emitDemoPlatformEvent=false).",
                "info",
                RequiredDataProperties: ["message"])
        ],
        Procedures =
        [
            new ModuleProcedureDeclaration(
                ProcedureGreet,
                "Greet",
                "Runs HelloWorld with a name shown in operator output.",
                Category: "Demo",
                ProcedureLaunchKind.Workflow,
                DefinitionId.Value,
                InputSpecification.For<GreetInputs>()),
            new ModuleProcedureDeclaration(
                ProcedurePing,
                "Operation ping",
                "Starts the Sample.HelloWorld.DoWork operation with a message (procedure launch / provenance).",
                Category: "Demo",
                ProcedureLaunchKind.Operation,
                OperationDefId.Value,
                InputSpecification.For<PingInputs>())
        ]
    };

    public async IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return new WorkflowDefinition(
            DefinitionId,
            "HelloWorld",
            ModuleId,
            new[] { "Validate", "DoWork", "Complete" },
            WorkflowCategory.Command,
            RequiredPermissions:
            [
                new PermissionDescriptor("workflow.execute", new ResourceDescriptor("WorkflowInstance", $"module:{ModuleId}"))
            ])
        {
            // No step changes anything outside this run, so each may run again after a worker was lost.
            StepsSafeToRepeat = ["Validate", "DoWork", "Complete"]
        };
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public async IAsyncEnumerable<OperationDefinition> GetOperationsAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return new OperationDefinition(
            OperationDefId,
            // MVP contract: `OperationDefinition.Name` is used as the single handler "step name".
            "DoWork",
            ModuleId,
            OperationCategory.Command,
            Inputs: InputSpecification.For<DoWorkInputs>(),
            RequiredPermissions:
            [
                new PermissionDescriptor(
                    ActionConstants.OperationExecute,
                    new ResourceDescriptor(ResourceTypeConstants.OperationDefinition, ScopeKeyConstants.Module(ModuleId)))
            ])
        {
            SafeToRepeat = true
        };

        await Task.CompletedTask.ConfigureAwait(false);
    }

    public void RegisterStepHandlers(IStepHandlerRegistry registry)
    {
        // Register handlers for every step declared by the workflow definition so the sample
        // truthfully exercises the worker-side step pipeline and step-instance recording.
        registry.Register(ModuleId, "Validate", new HelloWorldValidateStepHandler());
        registry.Register(ModuleId, "DoWork", new HelloWorldDoWorkStepHandler());
        registry.Register(ModuleId, "Complete", new HelloWorldCompleteStepHandler());
    }

    public IntegrationConfiguration GetIntegrationConfiguration() => HelloWorldIntegrationConfiguration.Create();
}
