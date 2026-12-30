using System.Data;
using System.Text.Json;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.OperationItems;
using Apperture.Core.Domain.Procedures;
using Apperture.ModuleSdk;
using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Integration.Testing;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Moq;
using Sample.FileImport;
using Sample.HelloWorld;
using Xunit;

namespace Apperture.UnitTests.ModuleSdk;

/// <summary>
/// The module test host treats inputs as production does, so a module's own tests catch a step that reads something nobody can
/// supply. The host tests of each module therefore also show that its steps read declared inputs only.
/// </summary>
public sealed class DeclaredInputContractTests
{
    [Fact]
    public async Task A_step_that_looks_up_an_undeclared_name_fails_the_test_that_runs_it()
    {
        var run = () => IntegrationProcedureTestHost.For(new LookupModule("forgotten")).ExecuteProcedureAsync(LookupModule.ProcedureId);

        (await run.Should().ThrowAsync<UndeclaredInputException>()).Which.InputName.Should().Be("forgotten");
    }

    [Theory]
    [InlineData("declared")]
    [InlineData("__appertureRunId")]
    public async Task A_step_may_look_up_a_declared_name_and_the_worker_keys(string name)
    {
        var execution = await IntegrationProcedureTestHost.For(new LookupModule(name)).ExecuteProcedureAsync(LookupModule.ProcedureId);

        execution.Outcome.Kind.Should().Be(ProcedureOutcomeKind.Succeeded);
    }

    [Fact]
    public async Task A_launch_that_production_refuses_is_refused_here()
    {
        var run = () => IntegrationProcedureTestHost.For(new FileImportModule())
            .ExecuteProcedureAsync("Sample.FileImport.procedures.import", new Dictionary<string, object?> { ["fixtureId"] = "customers-valid", ["retryMode"] = true });

        await run.Should().ThrowAsync<InvalidOperationException>().WithMessage("*would be refused*'retryMode' is set by Apperture*");
    }

    [Fact]
    public async Task The_name_an_operator_types_is_in_the_result_of_both_procedures()
    {
        var greeting = await HelloWorld().ExecuteProcedureAsync(
            "Sample.HelloWorld.procedures.greet", new Dictionary<string, object?> { ["name"] = "Ada" });
        var ping = await HelloWorld().ExecuteProcedureAsync(
            "Sample.HelloWorld.procedures.opPing", new Dictionary<string, object?> { ["message"] = "hi", ["name"] = "Ada" });

        Payload(greeting).Should().Contain("completed for Ada.");
        Payload(ping).Should().Contain("Hello, Ada!");
    }

    [Theory]
    [InlineData("inline", "inline diagnostics")]
    [InlineData("withheld", "withheld diagnostics")]
    public async Task Every_demo_switch_of_the_greeting_can_be_reached_from_its_form(string failureMode, string summary)
    {
        var execution = await HelloWorld().ExecuteProcedureAsync(
            "Sample.HelloWorld.procedures.greet", new Dictionary<string, object?> { ["name"] = "Ada", ["failureMode"] = failureMode });

        execution.Outcome.ErrorMessage.Should().Contain(summary);
    }

    [Fact]
    public async Task The_demo_event_can_be_switched_off_from_the_form()
    {
        var execution = await HelloWorld().ExecuteProcedureAsync(
            "Sample.HelloWorld.procedures.greet", new Dictionary<string, object?> { ["name"] = "Ada", ["emitDemoPlatformEvent"] = false });

        execution.Outcome.Kind.Should().Be(ProcedureOutcomeKind.Succeeded);
        execution.PublishedEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, "Hello, Ada.")]
    [InlineData("Good morning", "Good morning, Ada.")]
    public async Task A_saved_greeting_prefix_is_in_the_event_of_the_run(string? saved, string expected)
    {
        var host = HelloWorld();
        if (saved is not null)
            host.WithSetting("modules.sample.helloworld.demo.greetingPrefix", saved);

        var execution = await host.ExecuteProcedureAsync("Sample.HelloWorld.procedures.greet", new Dictionary<string, object?> { ["name"] = "Ada" });

        JsonSerializer.Serialize(execution.PublishedEvents.Should().ContainSingle().Which.Payload).Should().Contain(expected);
    }

    private static string Payload(IntegrationProcedureExecution execution) =>
        JsonSerializer.Serialize(((OperatorExecutionResult)execution.Result!).SuccessPayload);

    private static IntegrationProcedureTestHost HelloWorld() =>
        IntegrationProcedureTestHost.For(new HelloWorldModule()).WithSlot("Db", new Func<object?>(() => Mock.Of<IDbConnection>()));

    private sealed class LookupInputs
    {
        public string? Declared { get; init; }
    }

    private sealed class LookupModule(string name) : ModuleBase, IModuleStepHandlerRegistrar
    {
        public const string ProcedureId = "Test.Lookup.procedures.run";

        public override ModuleManifest GetManifest() => new("Test.Lookup", "Lookup", "1.0.0", "Test module")
        {
            Procedures =
            [
                new ModuleProcedureDeclaration(ProcedureId, "Run", null, null, ProcedureLaunchKind.Workflow, "Test.Lookup.Flow", InputSpecification.For<LookupInputs>()),
            ],
        };

        public override async IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new WorkflowDefinition(new WorkflowDefinitionId("Test.Lookup.Flow"), "Flow", "Test.Lookup", ["Look"]);
        }

        public void RegisterStepHandlers(IStepHandlerRegistry registry) => registry.Register("Test.Lookup", "Look", new LookupStep(name));
    }

    private sealed class LookupStep(string name) : IStepHandler
    {
        public ValueTask<object?> ExecuteAsync(
            IStepExecutionContext context, IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken = default)
        {
            parameters.TryGetValue(name, out _);
            return ValueTask.FromResult<object?>(null);
        }
    }
}
