using Apperture.Core.Application.Execution;
using Apperture.Core.Domain.Operations;
using Apperture.ModuleSdk;
using Apperture.ModuleSdk.Abstractions;
using Apperture.RuntimeHost.Windows.WorkerHost;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel;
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

    private sealed class TestModule(string id, string[] workflowSteps, string[] operations, string[] handlers)
        : ModuleBase, IOperationDefinitionProvider, IModuleStepHandlerRegistrar
    {
        public override ModuleManifest GetManifest() => new(id, id, "1.0.0", "Test module");

        public override async IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new WorkflowDefinition(new WorkflowDefinitionId($"{id}.Flow"), "Flow", id, workflowSteps);
        }

        public async IAsyncEnumerable<OperationDefinition> GetOperationsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            foreach (var name in operations)
                yield return new OperationDefinition(new OperationId($"{id}.{name}"), name, id, OperationCategory.Command, null, []);
        }

        public void RegisterStepHandlers(IStepHandlerRegistry registry)
        {
            foreach (var step in handlers)
                registry.Register(id, step, Mock.Of<IStepHandler>());
        }
    }
}
