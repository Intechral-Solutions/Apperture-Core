using System.Data;
using System.Text.Json;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.Integration;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Environment;
using Apperture.Core.Domain.Integration;
using Apperture.Core.Domain.Procedures;
using Apperture.Core.Domain.Scheduling;
using Apperture.Core.Domain.Workflow;
using Apperture.ControlPlane.Security;
using Apperture.IntegrationTests.Audit;
using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.ModuleSdk.Testing.Signals;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Migrations;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Dispatch.SqlServer;
using Apperture.RuntimePlane.Engine;
using Apperture.RuntimePlane.Engine.Integration;
using Apperture.RuntimePlane.Engine.PlatformEvents;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Proof.CampusNexus.StudentReview;
using Sample.FileImport;
using Sample.FileImport.Contracts;
using Sample.HelloWorld;
using Unisa.CampusNexus.PaymentPlans;
using Xunit;
using static Apperture.IntegrationTests.Audit.SettingSecretOwnershipSqlSupport;

namespace Apperture.IntegrationTests;

/// <summary>
/// A run started by a schedule gets its values as one started by a person does, through SQL Server and the real worker parts: the
/// scheduler starts it, and the start request processor runs it on a context of its own.
/// </summary>
[Collection(SqlServerIntegrationCollection.Name)]
public sealed class OneLaunchPathSqlServerTests : IClassFixture<AuditIsolationCatalogs>
{
    private const string Greeting = "Sample.HelloWorld.HelloWorld";
    private const string Greet = "Sample.HelloWorld.procedures.greet";
    private const string ImportFlow = "Sample.FileImport.Import";
    private const string Import = "Sample.FileImport.procedures.import";

    private static readonly DateTimeOffset AsOfUtc = new(2025, 6, 15, 12, 1, 30, TimeSpan.Zero);

    private static readonly IModule[] Modules = [new HelloWorldModule(), new FileImportModule(), new UnisaCampusNexusPaymentPlansModule(), new ProofCampusNexusStudentReviewModule()];

    private static readonly IntegrationConfigurationRegistry Configurations = new(Modules
        .OfType<IIntegrationConfigurationContributor>()
        .Select(m => new ModuleIntegrationConfigurationBinding(((IModule)m).GetManifest().Id, m.GetIntegrationConfiguration())));

    private static readonly CompositeIntegrationSettingDefinitionRegistry Definitions = new(new IntegrationSettingDefinitionRegistry(), Configurations);

    private readonly AuditIsolationCatalogs _catalogs;

    public OneLaunchPathSqlServerTests(AuditIsolationCatalogs catalogs) => _catalogs = catalogs;

    public static TheoryData<bool> Isolation => [false, true];

    [Theory]
    [MemberData(nameof(Isolation))]
    public async Task A_scheduled_greeting_greets_the_name_that_its_schedule_holds(bool rcsi)
    {
        var scratch = _catalogs.For(rcsi);
        var integrationId = await NewIntegrationAsync(scratch, "Sample.HelloWorld");
        var scheduleId = await NewScheduleAsync(scratch, integrationId, Greeting, Greet, """{"name":"Ada"}""");

        await CycleAsync(scratch, scheduleId, AsOfUtc);
        var run = await ExecuteAsync(scratch, await RunIdAsync(scratch, scheduleId));

        run.Failure.Should().BeNull();
        run.Status.Should().Be(WorkflowLifecycleStatusNames.Completed);
        run.Summary.Should().Be("HelloWorld workflow completed for Ada.");
    }

    [Theory]
    [MemberData(nameof(Isolation))]
    public async Task Changing_the_most_rows_setting_changes_the_next_import_by_hand_and_by_schedule(bool rcsi)
    {
        var scratch = _catalogs.For(rcsi);
        var integrationId = await NewIntegrationAsync(scratch, "Sample.FileImport");
        var scheduleId = await NewScheduleAsync(scratch, integrationId, ImportFlow, Import, $$"""{"fixtureId":"{{FileImportFixtureIds.CustomersValid}}"}""");
        var asOf = AsOfUtc;

        foreach (var most in new[] { 1, 2 })
        {
            await SetAsync(scratch, integrationId, FileImportSettingKeys.MaxRowsPerImport, most.ToString(System.Globalization.CultureInfo.InvariantCulture));

            var byHand = await ExecuteAsync(scratch, await StartByHandAsync(scratch, integrationId));
            await CycleAsync(scratch, scheduleId, asOf);
            var bySchedule = await ExecuteAsync(scratch, await RunIdAsync(scratch, scheduleId));
            asOf = DateTimeOffset.UtcNow.AddMinutes(2);

            byHand.Failure.Should().BeNull();
            byHand.Imported.Should().Be(most);
            bySchedule.Failure.Should().BeNull();
            bySchedule.Imported.Should().Be(most);
        }
    }

    [Theory]
    [MemberData(nameof(Isolation))]
    public async Task A_schedule_whose_inputs_stop_fitting_starts_no_run_and_runs_again_once_corrected(bool rcsi)
    {
        var scratch = _catalogs.For(rcsi);
        var integrationId = await NewIntegrationAsync(scratch, "Sample.HelloWorld");
        var scheduleId = await NewScheduleAsync(scratch, integrationId, Greeting, Greet, """{"nickname":"Ada"}""");

        (await CycleAsync(scratch, scheduleId, AsOfUtc)).DispatchedCount.Should().Be(0);

        await using (var db = scratch.NewDb())
        {
            var held = await db.ScheduleRuns.AsNoTracking().SingleAsync(r => r.ScheduleId == scheduleId);
            held.Outcome.Should().Be("BlockedByInputs");
            held.OutcomeReason.Should().Contain("name is required").And.Contain("'nickname'");
            (await db.WorkflowStartRequests.AsNoTracking().CountAsync(r => r.IntegrationId == integrationId)).Should().Be(0);
            (await db.AuditLogs.AsNoTracking().CountAsync(a => a.ScheduleId == scheduleId && a.Action == SchedulerAuditActionNames.BlockedByInputs)).Should().Be(1);
            await db.ScheduleDefinitions.Where(s => s.Id == scheduleId).ExecuteUpdateAsync(u => u.SetProperty(s => s.InputsJson, """{"name":"Ada"}"""));
        }

        (await CycleAsync(scratch, scheduleId, DateTimeOffset.UtcNow.AddMinutes(2))).DispatchedCount.Should().Be(1);
        (await ExecuteAsync(scratch, await RunIdAsync(scratch, scheduleId))).Summary.Should().Be("HelloWorld workflow completed for Ada.");
    }

    /// <summary>A reason longer than its column would leave the firing claimed for ever.</summary>
    [Theory]
    [MemberData(nameof(Isolation))]
    public async Task A_very_long_reason_still_ends_the_firing(bool rcsi)
    {
        var scratch = _catalogs.For(rcsi);
        var integrationId = await NewIntegrationAsync(scratch, "Sample.HelloWorld");
        var unknown = Enumerable.Range(0, 100).ToDictionary(i => $"an-input-that-nobody-declared-{i}", _ => "x");
        var scheduleId = await NewScheduleAsync(scratch, integrationId, Greeting, Greet, JsonSerializer.Serialize(unknown));

        await CycleAsync(scratch, scheduleId, AsOfUtc);

        await using var db = scratch.NewDb();
        var held = await db.ScheduleRuns.AsNoTracking().SingleAsync(r => r.ScheduleId == scheduleId);
        held.Outcome.Should().Be("BlockedByInputs");
        held.OutcomeReason.Should().EndWith("…");
    }

    [Theory]
    [MemberData(nameof(Isolation))]
    public async Task A_firing_taken_over_from_a_stopped_worker_starts_no_second_run(bool rcsi)
    {
        var scratch = _catalogs.For(rcsi);
        var integrationId = await NewIntegrationAsync(scratch, "Sample.HelloWorld");
        var scheduleId = await NewScheduleAsync(scratch, integrationId, Greeting, Greet, """{"name":"Ada"}""");
        await CycleAsync(scratch, scheduleId, AsOfUtc);
        var started = await RunIdAsync(scratch, scheduleId);
        // The first worker stopped after it had started the run and before it had recorded that.
        await using (var db = scratch.NewDb())
        {
            await db.ScheduleRuns.Where(r => r.ScheduleId == scheduleId).ExecuteUpdateAsync(u => u
                .SetProperty(r => r.Outcome, "InProgress").SetProperty(r => r.RunId, (string?)null)
                .SetProperty(r => r.StartedAtUtc, DateTimeOffset.UtcNow.AddHours(-1)));
        }

        (await CycleAsync(scratch, scheduleId, DateTimeOffset.UtcNow)).RecoveredStaleCount.Should().Be(1, "the second worker takes the firing over");

        await using var read = scratch.NewDb();
        var firing = await read.ScheduleRuns.AsNoTracking().Where(r => r.ScheduleId == scheduleId).OrderBy(r => r.FireTimeUtc).FirstAsync();
        firing.Outcome.Should().Be("Dispatched");
        firing.RunId.Should().Be(started, "the firing ends with the run that the first worker had started");
        (await read.WorkflowStartRequests.AsNoTracking().CountAsync(r => r.IntegrationId == integrationId
            && r.IdempotencyKey == $"schedule:{scheduleId}:{new DateTimeOffset(2025, 6, 15, 12, 1, 0, TimeSpan.Zero):O}")).Should().Be(1);
    }

    /// <summary>Rows as the previous release wrote them, through the real migration.</summary>
    [Theory]
    [MemberData(nameof(Isolation))]
    public async Task Existing_schedules_are_handled_as_the_migration_plan_says(bool rcsi)
    {
        await using var scratch = await AuditIsolation.CreateAtMigrationAsync("Apperture_Inp12Migration", rcsi, "20261229120000_Sdk82a_StartRequestClaims");
        var hello = await NewIntegrationAsync(scratch, "Sample.HelloWorld");
        var unisa = await NewIntegrationAsync(scratch, UnisaCampusNexusPaymentPlansConstants.ModuleId);
        var review = await NewIntegrationAsync(scratch, "Proof.CampusNexus.StudentReview");
        await OldScheduleAsync("runs", review, "workflowDefinitionId", ScheduledJobType.WorkflowExecution, Modules[3].GetManifest().Procedures![0].TargetDefinitionId);
        await OldScheduleAsync("needs", hello, "workflowDefinitionId", ScheduledJobType.WorkflowExecution, Greeting);
        await OldScheduleAsync("needsop", hello, "operationDefinitionId", ScheduledJobType.ModuleOperationExecution, "Sample.HelloWorld.DoWork");
        await OldScheduleAsync("several", unisa, "workflowDefinitionId", ScheduledJobType.WorkflowExecution, Modules[2].GetManifest().Procedures![0].TargetDefinitionId);

        await OldScheduleAsync("undescribed", hello, "workflowDefinitionId", ScheduledJobType.WorkflowExecution, ImportFlow);
        await OldScheduleAsync("loose", null, "workflowDefinitionId", ScheduledJobType.WorkflowExecution, Greeting);

        await scratch.MigrateToCurrentAsync();

        await using (var db = scratch.NewDb())
        {
            (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(Inp12_OneLaunchPath.MigrationId);
            var schedules = await db.ScheduleDefinitions.AsNoTracking().ToListAsync();
            schedules.Should().HaveCount(6).And.OnlyContain(s => s.Enabled && s.ProcedureId == null && s.InputsJson == null);
        }

        foreach (var id in new[] { "runs", "needs", "needsop", "several", "undescribed", "loose" })
            await CycleAsync(scratch, id, AsOfUtc);

        await using var read = scratch.NewDb();
        var outcomes = await read.ScheduleRuns.AsNoTracking().ToDictionaryAsync(r => r.ScheduleId, r => r);
        outcomes["runs"].Outcome.Should().Be("Dispatched", outcomes["runs"].OutcomeReason ?? "");
        outcomes["needs"].Outcome.Should().Be("BlockedByInputs");
        outcomes["needs"].OutcomeReason.Should().Contain("name is required");
        outcomes["needsop"].Outcome.Should().Be("BlockedByInputs");
        outcomes["needsop"].OutcomeReason.Should().Contain("message is required");
        outcomes["several"].Outcome.Should().Be("BlockedByInputs");
        outcomes["several"].OutcomeReason.Should().Contain("Choose the procedure");
        foreach (var id in new[] { "undescribed", "loose" })
        {
            outcomes[id].Outcome.Should().Be("Dispatched", outcomes[id].OutcomeReason ?? "");
            var asBefore = await read.WorkflowStartRequests.AsNoTracking().SingleAsync(r => r.RunId == outcomes[id].RunId);
            asBefore.ProcedureId.Should().BeNull("without an integration, or a procedure that starts its target, a schedule starts as before");
            asBefore.ParametersJson.Should().BeNull();
        }

        (await read.WorkflowStartRequests.AsNoTracking().CountAsync()).Should().Be(3);
        var started = await read.WorkflowStartRequests.AsNoTracking().SingleAsync(r => r.RunId == outcomes["runs"].RunId);
        started.ProcedureId.Should().Be(Modules[3].GetManifest().Procedures![0].Id, "the only procedure that starts the target is used");
        (await read.OperationStartRequests.AsNoTracking().CountAsync()).Should().Be(0);

        await scratch.MigrateToAsync("20261229120000_Sdk82a_StartRequestClaims");
        (await scratch.ScalarAsync<int>("SELECT COUNT(*) FROM ScheduleDefinitions;")).Should().Be(6, "going back drops the new columns only");

        async Task OldScheduleAsync(string id, string? integrationId, string key, ScheduledJobType type, string definitionId) =>
            await scratch.ExecuteAsync(
                $$"""
                INSERT INTO ScheduleDefinitions (Id, IntegrationId, ResourceContextId, Name, RecurrenceExpression, TimeZone, Enabled, TargetJobType, TargetJobConfigurationJson, Version)
                VALUES (N'{{id}}', {{(integrationId is null ? "NULL" : $"N'{integrationId}'")}}, N'shared', N'{{id}}', N'* * * * *', N'UTC', 1, {{(int)type}}, N'{"{{key}}":"{{definitionId}}"}', 1);
                INSERT INTO ScheduleAssignments (Id, ScheduleId, RuntimePlaneId, DesiredVersion, AppliedVersion) VALUES (N'a{{id}}', N'{{id}}', N'p{{id}}', 1, 1);
                INSERT INTO ScheduleStates (AssignmentId, LastAttemptedUtc) VALUES (N'a{{id}}', '2025-06-15T12:00:00+00:00');
                """);
    }

    private static async Task<string> NewIntegrationAsync(AuditSqlScratch scratch, string moduleId)
    {
        var id = NewIntegrationId();
        await AddIntegrationAsync(scratch, id, moduleId);
        await scratch.ExecuteAsync($"UPDATE Integrations SET State = {(int)IntegrationState.Active} WHERE Id = N'{id}';");
        return id;
    }

    private static async Task<string> NewScheduleAsync(AuditSqlScratch scratch, string integrationId, string workflow, string procedureId, string? inputsJson)
    {
        var id = Guid.NewGuid().ToString("N")[..24];
        await using var db = scratch.NewDb();
        db.ScheduleDefinitions.Add(new ScheduleDefinitionEntity
        {
            Id = id, IntegrationId = integrationId, ResourceContextId = "shared", Name = id, RecurrenceExpression = "* * * * *", TimeZone = "UTC", Enabled = true,
            TargetJobType = (int)ScheduledJobType.WorkflowExecution, TargetJobConfigurationJson = $$"""{"workflowDefinitionId":"{{workflow}}"}""",
            Version = 1, ProcedureId = procedureId, InputsJson = inputsJson,
        });
        // A runtime plane of its own, so a cycle never picks up another case's schedule in the shared catalog.
        db.ScheduleAssignments.Add(new ScheduleAssignmentEntity { Id = "a" + id, ScheduleId = id, RuntimePlaneId = "p" + id, DesiredVersion = 1, AppliedVersion = 1 });
        db.ScheduleStates.Add(new ScheduleStateEntity { AssignmentId = "a" + id, LastAttemptedUtc = new DateTimeOffset(2025, 6, 15, 12, 0, 0, TimeSpan.Zero) });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task SetAsync(AuditSqlScratch scratch, string integrationId, string key, string value)
    {
        var (_, principal) = await ConnectionSqlHarness.AdminAsync(scratch);
        await using var db = scratch.NewDb();
        await IntegrationService(db, principal, Definitions).SetAsync(
            integrationId, key, new PlatformSettingUpdatePayload { ScalarValue = value }, await IntegrationRowVersionAsync(scratch, integrationId, key));
    }

    private static LaunchInputService Inputs(AppertureDbContext db) => new(
        new ProcedureRegistryService(Modules), new OperationRegistryService(Modules),
        new IntegrationSettingsResolver(Definitions, new SqlPlatformSettingValueRepository(db)));

    private static async Task<string> StartByHandAsync(AuditSqlScratch scratch, string integrationId)
    {
        await using var db = scratch.NewDb();
        var inputs = await Inputs(db).ResolveAsync(
            new LaunchTarget(ProcedureLaunchKind.Workflow, ImportFlow, Import), integrationId,
            new Dictionary<string, object?> { ["fixtureId"] = FileImportFixtureIds.CustomersValid }, InputSources.Entered);
        inputs.Message.Should().BeEmpty();
        var started = await new WorkflowStartDispatchService(new WorkflowDefinitionResolver(Modules), new SqlWorkflowPersistence(db), db)
            .StartAsync(new StartWorkflowRequest(
                new WorkflowDefinitionId(ImportFlow), inputs.Values, null, null, IntegrationId: integrationId, ProcedureId: Import, InputSources: inputs.Sources));
        return started!.RunId.Value;
    }

    private static async Task<ScheduleDispatchCycleResult> CycleAsync(AuditSqlScratch scratch, string scheduleId, DateTimeOffset asOfUtc)
    {
        await using var db = scratch.NewDb();
        var schedules = new SqlScheduleRepository(db);
        var workflows = new WorkflowDefinitionResolver(Modules);
        var operations = new OperationRegistryService(Modules);
        var runner = new ScheduleDispatchRunner(
            new CronScheduleEvaluator(schedules),
            schedules,
            new SchedulerLifecycleGuard(workflows, operations),
            new SqlIntegrationRepository(db),
            new WorkflowStartDispatchService(workflows, new SqlWorkflowPersistence(db), db),
            new OperationStartDispatchService(operations, db),
            new AlwaysReady(),
            new ProcedureRegistryService(Modules),
            Inputs(db),
            new SqlAuditService(db),
            new DefaultSchedulerHostIdentity("test"),
            new DefaultSchedulerClaimOptions(5));
        return await runner.RunCycleAsync(new RuntimePlaneId("p" + scheduleId), asOfUtc);
    }

    /// <summary>The run of the latest firing.</summary>
    private static async Task<string> RunIdAsync(AuditSqlScratch scratch, string scheduleId)
    {
        await using var db = scratch.NewDb();
        var firing = await db.ScheduleRuns.AsNoTracking().Where(r => r.ScheduleId == scheduleId).OrderByDescending(r => r.FireTimeUtc).FirstAsync();
        firing.Outcome.Should().Be("Dispatched", firing.OutcomeReason ?? "");
        return firing.RunId!;
    }

    private static async Task<(string Status, string? Failure, string? Summary, int Imported)> ExecuteAsync(AuditSqlScratch scratch, string runId)
    {
        var import = new FileImportModule();
        var registry = new StepHandlerRegistry();
        new HelloWorldModule().RegisterStepHandlers(registry);
        import.RegisterStepHandlers(registry);
        await using (var db = scratch.NewDb())
        {
            var scope = new IntegrationExecutionScopeAccessor();
            var settings = new IntegrationSettingsAccessor(
                scope, Configurations, new IntegrationSettingsResolver(Definitions, new SqlPlatformSettingValueRepository(db)), new NoSecrets());
            var executor = new DefaultWorkflowExecutor(
                new ScratchSlots(scratch.ConnectionString), registry, new RecordingModulePlatformEventEmitter(ModuleSignalRegistry.FromModules(Modules)),
                NullModuleOperationalLogger.Instance, NoOpModuleTelemetry.Instance, NullLoggerFactory.Instance, new SqlOperationItemStore(db), scope, settings);
            var processor = new WorkflowStartRequestProcessor(
                db, executor, new WorkflowDefinitionResolver(Modules), "worker", Options.Create(new WorkflowStartRequestLeaseOptions()),
                procedures: new ProcedureRegistryService(Modules));
            (await processor.TryClaimAsync(runId)).Should().BeTrue();
            await processor.ProcessClaimedAsync(runId);
        }

        await using var read = scratch.NewDb();
        var run = await read.OperationRuns.AsNoTracking().SingleAsync(r => r.Id == runId);
        var imported = await read.OperationItems.AsNoTracking().CountAsync(i => i.RunId == runId && i.Status == "Succeeded");
        return (run.Status, run.FailureSummary, run.CapturedOutputSummary, imported);
    }

    private sealed class AlwaysReady : IIntegrationDispatchReadinessEvaluator
    {
        public ValueTask<IntegrationReadinessProjection?> EvaluateForDispatchAsync(
            IntegrationId integrationId, string? procedureId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IntegrationReadinessProjection?>(new IntegrationReadinessProjection(integrationId.Value, "", true, 0, 0, []));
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
