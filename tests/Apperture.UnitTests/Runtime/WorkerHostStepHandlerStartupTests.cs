using System.Text.RegularExpressions;
using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Execution;
using Apperture.Core.Domain.Operations;
using Apperture.ModuleSdk;
using Apperture.ModuleSdk.Abstractions;
using Apperture.RuntimeHost.Windows.WorkerHost;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel;
using Apperture.UnitTests.Audit;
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

namespace Apperture.UnitTests.Runtime;

/// <summary>The worker refuses to start, before any other hosted service runs, when a module declares a step it has no handler for.</summary>
public sealed class WorkerHostStepHandlerStartupTests
{
    private static readonly Regex CheckedRegistration = new(@"\.AddWorkerHostStepHandlers\(\s*\)");
    private static readonly Regex OwnRegistration = new(@"(Add|TryAdd|Replace|ServiceDescriptor\.)\w*\s*<\s*IStepHandlerRegistry\b|new\s+StepHandlerRegistry\b");

    [Fact]
    public async Task Host_does_not_start_and_names_every_missing_handler()
    {
        var other = new StartRecorder();
        using var host = BuildHost(other,
            new TestModule("Test.One", workflowSteps: ["A", "B"], operations: ["Act"], handlers: ["A"]),
            new TestModule("Test.Two", workflowSteps: ["C"], operations: [], handlers: []));

        var start = () => host.StartAsync();

        var error = (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message;
        error.Should().Contain("module 'Test.One', workflow 'Test.One.Flow', step 'B'")
            .And.Contain("module 'Test.One', operation 'Test.One.Act', step 'Act'")
            .And.Contain("module 'Test.Two', workflow 'Test.Two.Flow', step 'C'")
            .And.NotContain("step 'A'");
        other.Started.Should().BeFalse("no worker loop may start on an incomplete module set");
    }

    [Fact]
    public async Task Host_does_not_start_when_only_an_operation_has_no_handler()
    {
        using var host = BuildHost(new StartRecorder(), new TestModule("Test.One", ["A"], ["Act"], ["A"]));

        var start = () => host.StartAsync();

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("operation 'Test.One.Act'");
    }

    [Fact]
    public async Task Host_starts_when_every_step_and_operation_has_a_handler()
    {
        var other = new StartRecorder();
        using var host = BuildHost(other, new TestModule("Test.One", ["A", "B"], ["Act"], ["A", "B", "Act"]));

        await host.StartAsync();

        other.Started.Should().BeTrue();
        host.Services.GetRequiredService<IStepHandlerRegistry>().Get("Test.One", "Act").Should().NotBeNull();
        await host.StopAsync();
    }

    [Fact]
    public async Task An_operation_handler_is_looked_up_by_the_module_id_on_the_operation_as_the_executor_does()
    {
        // The handler sits under the module's own id. The operation names another id, so the executor would find nothing.
        using var host = BuildHost(new StartRecorder(), new TestModule("Test.One", ["A"], ["Act"], ["A", "Act"], operationModuleId: "Test.Other"));

        var start = () => host.StartAsync();

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should()
            .Contain("module 'Test.One', operation 'Test.One.Act', step 'Act'");
    }

    [Fact]
    public async Task A_workflow_that_names_another_module_is_refused_so_its_handlers_cannot_be_looked_up_under_the_wrong_id()
    {
        using var host = BuildHost(new StartRecorder(), new TestModule("Test.One", ["A"], [], ["A"], workflowModuleId: "Test.Other"));

        var start = () => host.StartAsync();

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("declares ModuleId 'Test.Other'");
    }

    [Fact]
    public void The_worker_host_composes_its_step_handlers_through_the_checked_registration_only()
    {
        var program = RepositorySource.Find("Apperture.RuntimeHost/Apperture.RuntimeHost.Windows/Apperture.RuntimeHost.Windows.WorkerHost/Program.cs");

        program.Should().NotBeNull();
        CheckedRegistration.Count(program!.Code).Should().Be(1, "the startup check comes with this registration");
        OwnRegistration.IsMatch(program.Code).Should().BeFalse("a registry registered here would replace the checked one");
    }

    [Theory]
    [InlineData("services.AddSingleton<IStepHandlerRegistry>(sp => registry);")]
    [InlineData("services.AddSingleton<IStepHandlerRegistry, StepHandlerRegistry>();")]
    [InlineData("services.Replace(ServiceDescriptor.Singleton<IStepHandlerRegistry>(registry));")]
    [InlineData("var registry = new StepHandlerRegistry();")]
    public void Self_test_the_guard_catches_a_registry_of_its_own(string code) => OwnRegistration.IsMatch(code).Should().BeTrue();

    [Fact]
    public void Self_test_the_guard_ignores_a_use_of_the_registry() =>
        OwnRegistration.IsMatch("sp.GetRequiredService<IStepHandlerRegistry>()").Should().BeFalse();

    [Fact]
    public void Every_module_the_worker_ships_with_is_complete()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        var scopes = provider.GetRequiredService<IServiceScopeFactory>();
        IModule[] shipped =
        [
            new HelloWorldModule(), new FileImportModule(), new ApiPollingModule(),
            new UnisaCampusNexusPaymentPlansModule(scopes), new ProofCampusNexusStudentReviewModule(scopes, NullLoggerFactory.Instance)
        ];
        var services = new ServiceCollection();
        services.AddSingleton<IEnumerable<IModule>>(shipped);
        services.AddWorkerHostStepHandlers();
        using var worker = services.BuildServiceProvider();

        var build = () => worker.GetRequiredService<IStepHandlerRegistry>();

        build.Should().NotThrow();
    }

    [Fact]
    public async Task Host_does_not_start_when_a_time_limit_cannot_apply()
    {
        using var host = BuildHost(new StartRecorder(), new TestModule("Test.One", ["A"], ["Act"], ["A", "Act"])
        {
            StepLimits = new() { ["A"] = TimeSpan.Zero, ["Missing"] = TimeSpan.FromMinutes(1) },
            OperationLimit = TimeSpan.FromSeconds(-1)
        });

        var start = () => host.StartAsync();

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should()
            .Contain("step 'A'").And.Contain("'Missing', which is not one of its steps").And.Contain("operation 'Test.One.Act'");
    }

    [Fact]
    public async Task Host_does_not_start_when_a_repeat_rule_cannot_apply()
    {
        using var host = BuildHost(new StartRecorder(), new TestModule("Test.One", ["A", "B", "C"], ["Act"], ["A", "B", "C", "Act"])
        {
            SafeSteps = ["A", "B", "b"],
            RepeatLimits = new() { ["A"] = 10, ["B"] = 11, ["C"] = 2 },
            OperationRepeatLimit = 2
        });

        var start = () => host.StartAsync();

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should()
            .Contain("'Test.One.Flow' says that 'b' is safe to repeat, which is not one of its steps")
            .And.Contain("step 'B' repeats 11 times, which must be from 1 to 10")
            .And.Contain("step 'C' has a number of repeats but is not marked")
            .And.Contain("operation 'Test.One.Act' has a number of repeats but is not marked")
            .And.NotContain("step 'A'");
    }

    [Fact]
    public async Task Host_does_not_start_when_two_steps_differ_only_in_capital_letters()
    {
        using var host = BuildHost(new StartRecorder(), StepsThatDifferInCapitals());

        var start = () => host.StartAsync();

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should()
            .Contain("module 'Test.One'").And.Contain("differ only in capital letters");
    }

    [Fact]
    public void The_management_host_refuses_two_steps_that_differ_only_in_capital_letters()
    {
        var register = () => new ServiceCollection().AddKnownModules([StepsThatDifferInCapitals()]);

        register.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("module 'Test.One'").And.Contain("differ only in capital letters");
    }

    private static TestModule StepsThatDifferInCapitals() => new("Test.One", ["Load", "load"], [], ["Load", "load"]);

    private static IHost BuildHost(StartRecorder other, params IModule[] modules)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton<IHostedService>(other); // registered first, so order alone does not protect it
        builder.Services.AddSingleton<IEnumerable<IModule>>(modules);
        builder.Services.AddWorkerHostStepHandlers();
        return builder.Build();
    }

    private sealed class StartRecorder : IHostedService
    {
        public bool Started { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            Started = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class TestModule(string id, string[] workflowSteps, string[] operations, string[] handlers, string? workflowModuleId = null, string? operationModuleId = null)
        : ModuleBase, IOperationDefinitionProvider, IModuleStepHandlerRegistrar
    {
        public Dictionary<string, TimeSpan> StepLimits { get; init; } = [];

        public TimeSpan? OperationLimit { get; init; }

        public string[] SafeSteps { get; init; } = [];

        public Dictionary<string, int> RepeatLimits { get; init; } = [];

        public int? OperationRepeatLimit { get; init; }

        public override ModuleManifest GetManifest() => new(id, id, "1.0.0", "Test module");

        public override async IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new WorkflowDefinition(new WorkflowDefinitionId($"{id}.Flow"), "Flow", workflowModuleId ?? id, workflowSteps) { StepTimeLimits = StepLimits, StepsSafeToRepeat = SafeSteps, StepRepeatLimits = RepeatLimits };
        }

        public async IAsyncEnumerable<OperationDefinition> GetOperationsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            foreach (var name in operations)
                yield return new OperationDefinition(new OperationId($"{id}.{name}"), name, operationModuleId ?? id, OperationCategory.Command, null, []) { TimeLimit = OperationLimit, RepeatLimit = OperationRepeatLimit };
        }

        public void RegisterStepHandlers(IStepHandlerRegistry registry)
        {
            foreach (var step in handlers)
                registry.Register(id, step, Mock.Of<IStepHandler>());
        }
    }
}
