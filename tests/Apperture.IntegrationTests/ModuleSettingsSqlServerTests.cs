using System.Data;
using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.Integration;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Workflow;
using Apperture.IntegrationTests.Audit;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Core.Application.PlatformEvents;
using Apperture.RuntimePlane.Engine.PlatformEvents;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.ModuleSdk.Testing.Signals;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Dispatch.SqlServer;
using Apperture.RuntimePlane.Engine;
using Apperture.RuntimePlane.Engine.Integration;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sample.ApiPolling;
using Sample.HelloWorld;
using Xunit;
using static Apperture.IntegrationTests.Audit.SettingSecretOwnershipSqlSupport;

namespace Apperture.IntegrationTests;

/// <summary>A module setting saved in SQL Server is what the step of the next run reads, and a refused one leaves no trace.</summary>
[Collection(SqlServerIntegrationCollection.Name)]
public sealed class ModuleSettingsSqlServerTests : IClassFixture<AuditIsolationCatalogs>
{
    private const string Workflow = "Sample.HelloWorld.HelloWorld";
    private const string Greet = "Sample.HelloWorld.procedures.greet";
    private const string Prefix = "modules.sample.helloworld.demo.greetingPrefix";
    private const string Emit = "modules.sample.helloworld.demo.emitNotificationOnComplete";

    private static readonly IModule[] Modules = [new HelloWorldModule(), new ApiPollingModule()];

    private static readonly IntegrationConfigurationRegistry Configurations = new(Modules
        .Select(m => new ModuleIntegrationConfigurationBinding(m.GetManifest().Id, ((IIntegrationConfigurationContributor)m).GetIntegrationConfiguration())));

    private static readonly CompositeIntegrationSettingDefinitionRegistry Definitions = new(new IntegrationSettingDefinitionRegistry(), Configurations, Modules);

    private readonly AuditIsolationCatalogs _catalogs;

    public ModuleSettingsSqlServerTests(AuditIsolationCatalogs catalogs) => _catalogs = catalogs;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Changing_the_greeting_changes_the_event_of_the_next_run(bool rcsi)
    {
        var scratch = _catalogs.For(rcsi);
        var integrationId = await NewIntegrationAsync(scratch);

        (await RunGreetAsync(scratch, integrationId)).Should().Contain("Hello, Ada.");
        await SetAsync(scratch, integrationId, Prefix, "Good morning");
        (await RunGreetAsync(scratch, integrationId)).Should().Contain("Good morning, Ada.");
        await SetAsync(scratch, integrationId, Prefix, "Good evening");
        (await RunGreetAsync(scratch, integrationId)).Should().Contain("Good evening, Ada.");
    }

    /// <summary>The previous release wrote the value as JSON text under the same key.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_value_saved_before_the_upgrade_is_still_read(bool rcsi)
    {
        var scratch = _catalogs.For(rcsi);
        var integrationId = await NewIntegrationAsync(scratch);
        await InsertRowAsync(scratch, PlatformSettingScopeConstants.IntegrationKind, integrationId, Prefix, "\"Welcome back\"");

        (await RunGreetAsync(scratch, integrationId)).Should().Contain("Welcome back, Ada.");
    }

    [Theory]
    [InlineData(false, Emit, "perhaps", "must be true or false")]
    [InlineData(true, Emit, "perhaps", "must be true or false")]
    [InlineData(false, "modules.sample.apipolling.pageSize", "5", "Unknown integration setting key")]
    [InlineData(true, "modules.sample.apipolling.pageSize", "5", "Unknown integration setting key")]
    public async Task A_refused_value_saves_and_audits_nothing(bool rcsi, string key, string value, string reason)
    {
        var scratch = _catalogs.For(rcsi);
        var integrationId = await NewIntegrationAsync(scratch);
        Definitions.TryGet(key).Should().NotBeNull("the refusal must not be because the setting does not exist at all");
        await SetAsync(scratch, integrationId, Prefix, "Kept");
        var before = await CountsAsync(scratch);

        var set = () => SetAsync(scratch, integrationId, key, value);

        (await set.Should().ThrowAsync<ArgumentException>()).Which.Message.Should().Contain(reason);
        (await CountsAsync(scratch)).Should().Be(before);
        (await RunGreetAsync(scratch, integrationId)).Should().Contain("Kept, Ada.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_saved_value_the_step_cannot_use_stops_the_run_and_names_the_setting(bool rcsi)
    {
        var scratch = _catalogs.For(rcsi);
        var integrationId = await NewIntegrationAsync(scratch);
        await InsertRowAsync(scratch, PlatformSettingScopeConstants.IntegrationKind, integrationId, Emit, "\"perhaps\"");

        var run = await RunAsync(scratch, integrationId);

        run.Events.Should().BeEmpty();
        run.Status.Should().Be(WorkflowLifecycleStatusNames.Failed);
        run.Failure.Should().Contain(Emit);
    }

    private static async Task<string> NewIntegrationAsync(AuditSqlScratch scratch)
    {
        var id = NewIntegrationId();
        await AddIntegrationAsync(scratch, id, "Sample.HelloWorld");
        return id;
    }

    private static async Task SetAsync(AuditSqlScratch scratch, string integrationId, string key, string value)
    {
        var (_, principal) = await ConnectionSqlHarness.AdminAsync(scratch);
        await using var db = scratch.NewDb();
        await IntegrationService(db, principal, Definitions).SetAsync(
            integrationId, key, new PlatformSettingUpdatePayload { ScalarValue = value }, await IntegrationRowVersionAsync(scratch, integrationId, key));
    }

    private static async Task<(int Settings, int Audits)> CountsAsync(AuditSqlScratch scratch) =>
        (await scratch.ScalarAsync<int>("SELECT COUNT(*) FROM PlatformSettingValues;"),
            await scratch.ScalarAsync<int>("SELECT COUNT(*) FROM AuditLogs WHERE TargetType LIKE N'%etting%';"));

    private static async Task<string> RunGreetAsync(AuditSqlScratch scratch, string integrationId)
    {
        var run = await RunAsync(scratch, integrationId);
        run.Failure.Should().BeNull();
        run.Status.Should().Be(WorkflowLifecycleStatusNames.Completed);
        return run.Events.Should().ContainSingle().Which.DataJson;
    }

    /// <summary>Starts the greeting as the web host does, then runs it on a context of its own as the worker does.</summary>
    private static async Task<(string Status, string? Failure, IReadOnlyList<RecordedPlatformEvent> Events)> RunAsync(AuditSqlScratch scratch, string integrationId)
    {
        string runId;
        await using (var db = scratch.NewDb())
        {
            var started = await new WorkflowStartDispatchService(new WorkflowDefinitionResolver(Modules), new SqlWorkflowPersistence(db), db)
                .StartAsync(new StartWorkflowRequest(
                    new WorkflowDefinitionId(Workflow), new Dictionary<string, object?> { ["name"] = "Ada" }, null, null,
                    IntegrationId: integrationId, ProcedureId: Greet));
            runId = started!.RunId.Value;
        }

        var events = new RecordingModulePlatformEventEmitter(ModuleSignalRegistry.FromModules(Modules));
        await using (var db = scratch.NewDb())
        {
            var registry = new StepHandlerRegistry();
            new HelloWorldModule().RegisterStepHandlers(registry);
            var scope = new IntegrationExecutionScopeAccessor();
            var settings = new IntegrationSettingsAccessor(
                scope, Configurations, new IntegrationSettingsResolver(Definitions, new SqlPlatformSettingValueRepository(db)), new NoSecrets());
            var executor = new DefaultWorkflowExecutor(
                new ScratchSlots(scratch.ConnectionString), registry, events, NullModuleOperationalLogger.Instance, NoOpModuleTelemetry.Instance,
                NullLoggerFactory.Instance, operationItemStore: null, scope, settings);
            var processor = new WorkflowStartRequestProcessor(
                db, executor, new WorkflowDefinitionResolver(Modules), "worker", Options.Create(new WorkflowStartRequestLeaseOptions()),
                procedures: new ProcedureRegistryService(Modules));
            (await processor.TryClaimAsync(runId)).Should().BeTrue();
            await processor.ProcessClaimedAsync(runId);
        }

        await using var read = scratch.NewDb();
        var run = await read.OperationRuns.SingleAsync(r => r.Id == runId);
        return (run.Status, run.FailureSummary, events.EmittedEvents);
    }

    private sealed class NoSecrets : ISettingSecretResolver
    {
        public ValueTask<string> ResolveIntegrationSettingAsync(
            string integrationId, string key, string? reference, SettingSecretResolutionPath path, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<string> ResolvePlatformSettingAsync(
            string key, string? reference, SettingSecretResolutionPath path, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<string> ResolveDeploymentConfiguredAsync(string reference, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class ScratchSlots(string connectionString) : IRuntimeSlotResolver
    {
        public ValueTask<T?> ResolveSlotAsync<T>(string moduleId, string slotName, CancellationToken cancellationToken = default) where T : class =>
            ValueTask.FromResult((IDbConnection)new SqlConnection(connectionString) as T);

        public ValueTask<T?> ResolveSlotAsync<T>(string moduleId, string slotName, string? integrationId, CancellationToken cancellationToken = default) where T : class =>
            ResolveSlotAsync<T>(moduleId, slotName, cancellationToken);
    }
}
