using Apperture.Core.Application.Execution;
using Apperture.Core.Domain.Operations;
using Apperture.Core.Domain.Procedures;
using Apperture.ControlPlane.Security;
using Apperture.ModuleSdk;
using Apperture.ModuleSdk.Abstractions;
using Apperture.RuntimeHost.Windows.WorkerHost;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Proof.CampusNexus.StudentReview;
using Sample.ApiPolling;
using Sample.FileImport;
using Sample.HelloWorld;
using Unisa.CampusNexus.PaymentPlans;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>A module whose inputs are faulty stops a host from starting, and the message says where to look.</summary>
public sealed class ModuleInputStartupTests
{
    private static readonly InputSpecification Faulty = new("bad", 1, [new InputField { Name = "region", Type = InputType.Choice }]);
    private static readonly InputSpecification Sound = new("good", 1, [new InputField { Name = "region", Type = InputType.Text }]);

    [Fact]
    public void Every_fault_names_its_module_its_procedure_or_operation_and_its_input()
    {
        var validate = () => ModuleInputValidator.ThrowIfInvalid(
            [new InputModule("Test.One", Faulty, Sound), new InputModule("Test.Two", Sound, Faulty), new InputModule("Test.Three", null, null)]);

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("module 'Test.One', procedure 'Test.One.procedures.run': Input 'region'")
            .And.Contain("module 'Test.Two', operation 'Test.Two.Act': Input 'region'")
            .And.NotContain("procedure 'Test.Two").And.NotContain("Test.Three");
    }

    [Fact]
    public async Task The_worker_does_not_start()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton<IEnumerable<IModule>>([new InputModule("Test.One", Faulty, null)]);
        builder.Services.AddWorkerHostStepHandlers();
        using var host = builder.Build();

        var start = () => host.StartAsync();

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("procedure 'Test.One.procedures.run'");
    }

    [Fact]
    public void The_management_host_does_not_start()
    {
        var register = () => new ServiceCollection().AddKnownModules([new InputModule("Test.One", null, Faulty)]);

        register.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("operation 'Test.One.Act'");
    }

    [Fact]
    public void Every_shipped_module_has_sound_inputs()
    {
        var validate = () => ModuleInputValidator.ThrowIfInvalid(ShippedModules());

        validate.Should().NotThrow();
    }

    internal static IModule[] ShippedModules()
    {
        var scopes = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        return
        [
            new HelloWorldModule(), new FileImportModule(), new ApiPollingModule(),
            new UnisaCampusNexusPaymentPlansModule(scopes), new ProofCampusNexusStudentReviewModule(scopes, NullLoggerFactory.Instance),
        ];
    }

    private sealed class InputModule(string id, InputSpecification? procedureInputs, InputSpecification? operationInputs) : ModuleBase, IOperationDefinitionProvider, IModuleStepHandlerRegistrar
    {
        public override ModuleManifest GetManifest() => new(id, id, "1.0.0", "Test module")
        {
            Procedures = [new ModuleProcedureDeclaration($"{id}.procedures.run", "Run", null, null, ProcedureLaunchKind.Operation, $"{id}.Act", procedureInputs)],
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
            yield return new OperationDefinition(new OperationId($"{id}.Act"), "Act", id, OperationCategory.Command, operationInputs, []);
        }

        public void RegisterStepHandlers(IStepHandlerRegistry registry) =>
            registry.Register(id, "Act", Mock.Of<IStepHandler>());
    }
}
