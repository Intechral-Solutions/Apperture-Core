using Apperture.ControlPlane.Security;
using Apperture.RuntimePlane.Dispatch.SqlServer;
using Apperture.Core.Application.Audit;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Workflow;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Persistence.SqlServer;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel;
using Apperture.UnitTests.Audit;
using Apperture.UnitTests.Inputs;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Sample.HelloWorld;
using Xunit;

namespace Apperture.UnitTests.ControlPlane;

public sealed class WorkflowRetryServiceTests
{
    private static readonly WorkflowDefinitionId WorkflowId = new("Sample.HelloWorld.HelloWorld");

    [Fact]
    public async Task RequestRetryAsync_FailedRun_CreatesNewRun_AndKeepsOriginalUnchanged()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "failed");
        var startRequest = SeedStartRequest(db, "r1", "i1", "failed");
        await db.SaveChangesAsync();

        var unit = new RecordingAuditedUnitOfWork();
        var service = CreateService(db, allowAuthz: true, unit);

        var result = await service.RequestRetryAsync(new OperationRunId("r1"));

        result.Should().NotBeNull();
        result!.OriginalRunId.Value.Should().Be("r1");
        result.RunId!.Value.Should().NotBe("r1");
        result.WorkflowDefinitionId.Value.Should().Be(WorkflowId.Value);

        var original = await db.OperationRuns.SingleAsync(x => x.Id == "r1");
        original.Status.Should().Be("failed");
        original.RetryOfRunId.Should().BeNull();

        var retryRun = await db.OperationRuns.SingleAsync(x => x.RetryOfRunId == "r1");
        retryRun.Status.Should().Be("requested");
        retryRun.CorrelationKey.Should().Be("corr-1");

        var retryStart = await db.WorkflowStartRequests.SingleAsync(x => x.RunId == retryRun.Id);
        retryStart.ParametersJson.Should().Be(startRequest.ParametersJson);
        retryStart.CorrelationId.Should().Be(startRequest.CorrelationId);
        retryStart.IdempotencyKey.Should().BeNull();

        var eventTypes = await db.WorkflowLifecycleEvents
            .Where(x => x.RunId == "r1" || x.RunId == retryRun.Id)
            .OrderBy(x => x.Id)
            .Select(x => x.EventType)
            .ToListAsync();
        eventTypes.Should().Contain("workflow.retry_requested");
        eventTypes.Should().Contain("workflow.dispatched");

        // The retry's start request and its audit row share the actor, which is the unit's own: nobody else can be named.
        retryStart.RequestedBy.Should().Be(unit.CurrentPrincipalActor.RecordedValue);
        unit.Actions.Should().Equal(AuditActionNames.WorkflowRetryRequested);
        var recorded = unit.Single(AuditActionNames.WorkflowRetryRequested);
        recorded.Target!.Type.Should().Be(AuditTargetTypes.WorkflowRun);
        recorded.Target.Id.Should().Be("r1", "the run being retried is the persisted target");
        recorded.Fields["retryRunId"].Should().Be(retryRun.Id);
        recorded.Fields["definitionId"].Should().Be(WorkflowId.Value);
        recorded.OutcomeCode.Should().Be(AuditOutcomeCodes.Requested);
    }

    /// <summary>A setting that changed since the first run must not change its retry, and the retry still says where each value came from.</summary>
    [Fact]
    public async Task A_retry_keeps_the_values_and_sources_of_the_original_when_the_setting_has_changed()
    {
        const string emit = "modules.sample.helloworld.demo.emitNotificationOnComplete";
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "failed");
        var original = SeedStartRequest(db, "r1", "i1", "failed");
        original.ProcedureId = "Sample.HelloWorld.procedures.greet";
        original.ParametersJson = """{"name":"Ada","emitDemoPlatformEvent":false}""";
        original.InputSourcesJson = """{"name":"schedule","emitDemoPlatformEvent":"setting"}""";
        await db.SaveChangesAsync();
        var inputs = TestLaunchInputs.For(new SavedTestSettings().With(emit, true), new HelloWorldModule());

        await CreateService(db, allowAuthz: true, inputs: inputs).RequestRetryAsync(new OperationRunId("r1"));

        var retry = await db.WorkflowStartRequests.SingleAsync(x => x.RunId != "r1");
        using var values = System.Text.Json.JsonDocument.Parse(retry.ParametersJson!);
        values.RootElement.GetProperty("name").GetString().Should().Be("Ada");
        values.RootElement.GetProperty("emitDemoPlatformEvent").GetBoolean().Should().BeFalse();
        var sources = Apperture.Shared.Kernel.Inputs.InputSources.FromJson(retry.InputSourcesJson);
        sources["name"].Should().Be("schedule");
        sources["emitDemoPlatformEvent"].Should().Be("setting");
    }

    [Fact]
    public async Task RequestRetryAsync_FromBlockedWorkRecovery_IsRecordedUnderTheRecoveryAction()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "failed");
        SeedStartRequest(db, "r1", "i1", "failed");
        await db.SaveChangesAsync();
        var unit = new RecordingAuditedUnitOfWork();
        var service = CreateService(db, allowAuthz: true, unit);

        var result = await service.RequestRetryAsync(new OperationRunId("r1"), WorkflowRetryChannel.BlockedWork);

        result!.RunId.Should().NotBeNull();
        unit.Actions.Should().Equal(AuditActionNames.BlockedWorkRetryRequested);
        unit.Single(AuditActionNames.BlockedWorkRetryRequested).Fields["retryRunId"].Should().Be(result.RunId!.Value);
    }

    [Fact]
    public async Task RequestRetryAsync_CancelledRun_CreatesNewRun_AndKeepsOriginalUnchanged()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "cancelled");
        SeedStartRequest(db, "r1", "i1", "cancelled");
        await db.SaveChangesAsync();

        var service = CreateService(db, allowAuthz: true);

        var result = await service.RequestRetryAsync(new OperationRunId("r1"));

        result.Should().NotBeNull();
        (await db.OperationRuns.SingleAsync(x => x.Id == "r1")).Status.Should().Be("cancelled");
        (await db.OperationRuns.SingleAsync(x => x.RetryOfRunId == "r1")).Should().NotBeNull();
    }

    [Fact]
    public async Task RequestRetryAsync_CompletedRun_ThrowsConflict()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "completed");
        SeedStartRequest(db, "r1", "i1", "completed");
        await db.SaveChangesAsync();

        var unit = new RecordingAuditedUnitOfWork();
        var service = CreateService(db, allowAuthz: true, unit);

        Func<Task> act = async () => await service.RequestRetryAsync(new OperationRunId("r1"));
        await act.Should().ThrowAsync<InvalidOperationException>();
        (await db.OperationRuns.CountAsync()).Should().Be(1);
        unit.Staged.Should().BeEmpty("a refused retry records no request");
    }

    [Fact]
    public async Task RequestRetryAsync_MissingRun_ReturnsNull()
    {
        var db = NewDb();
        var service = CreateService(db, allowAuthz: true);

        (await service.RequestRetryAsync(new OperationRunId("missing"))).Should().BeNull();
    }

    [Fact]
    public async Task RequestRetryAsync_Unauthorized_Throws()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "failed");
        SeedStartRequest(db, "r1", "i1", "failed");
        await db.SaveChangesAsync();

        var service = CreateService(db, allowAuthz: false);

        Func<Task> act = async () => await service.RequestRetryAsync(new OperationRunId("r1"));
        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        (await db.OperationRuns.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task RequestRetryAsync_DefinitionNotExecutable_ReturnsBlockedResult_NoNewRun()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "failed");
        SeedStartRequest(db, "r1", "i1", "failed");
        await db.SaveChangesAsync();

        var nullResolver = new NullDefinitionResolver();
        var dispatch = new WorkflowStartDispatchService(nullResolver, new SqlWorkflowPersistence(db), db);
        var unit = new RecordingAuditedUnitOfWork();
        var service = CreateService(db, dispatch, new AllowRetryAuthz(), unit, new RecordingAuditEventWriter());

        var result = await service.RequestRetryAsync(new OperationRunId("r1"));

        result.Should().NotBeNull();
        result!.IsBlocked.Should().BeTrue();
        result.BlockedReason.Should().NotBeNullOrEmpty();
        result.RunId.Should().BeNull();
        result.WorkflowInstanceId.Should().BeNull();
        result.Status.Should().Be("blocked");
        (await db.OperationRuns.CountAsync()).Should().Be(1);
        (await db.WorkflowLifecycleEvents.AnyAsync(x => x.EventType == "workflow.retry_requested")).Should().BeFalse();
        unit.Staged.Should().BeEmpty("a retry that created nothing records no request");
    }

    [Fact]
    public async Task RequestRetryAsync_WhenDispatchBlocked_RecordsTheRefusalAsTheRequesterWithTheOriginalRunsResourceContextId()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "failed", resourceContextId: "app-a");
        SeedStartRequest(db, "r1", "i1", "failed");
        await db.SaveChangesAsync();

        var nullResolver = new NullDefinitionResolver();
        var dispatch = new WorkflowStartDispatchService(nullResolver, new SqlWorkflowPersistence(db), db);
        var events = new RecordingAuditEventWriter();
        var service = CreateService(db, dispatch, new AllowRetryAuthz(), new RecordingAuditedUnitOfWork(), events);

        var result = await service.RequestRetryAsync(new OperationRunId("r1"));

        result.Should().NotBeNull();
        result!.IsBlocked.Should().BeTrue();
        var (refusal, actor, bestEffort) = events.Written.Should().ContainSingle().Which;
        refusal.Action.Should().Be(AuditActionNames.WorkflowRetryBlocked);
        refusal.Target!.Id.Should().Be("r1");
        refusal.Related.ResourceContextId.Should().Be("app-a");
        refusal.Related.RunId.Should().Be("r1");
        refusal.OutcomeCode.Should().Be(AuditOutcomeCodes.Blocked);
        actor.IsCurrentPrincipal.Should().BeTrue("the refusal is the requester's, never the literal 'system' it used to record");
        bestEffort.Should().BeTrue("a refusal is a W3 attempt: its write failing must not change the response");
    }

    [Fact]
    public async Task RequestRetryAsync_WhenTheRefusalCannotBeRecorded_StillAnswersBlocked()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "failed");
        SeedStartRequest(db, "r1", "i1", "failed");
        await db.SaveChangesAsync();
        var dispatch = new WorkflowStartDispatchService(new NullDefinitionResolver(), new SqlWorkflowPersistence(db), db);
        var service = CreateService(
            db, dispatch, new AllowRetryAuthz(), new RecordingAuditedUnitOfWork(), new RecordingAuditEventWriter { Fail = true });

        var result = await service.RequestRetryAsync(new OperationRunId("r1"));

        result!.IsBlocked.Should().BeTrue();
    }

    [Fact]
    public async Task RequestRetryAsync_WhenTheSavedInputsNoLongerFit_IsRefusedNamingEveryField_NoNewRun()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "failed");
        SeedGreetRequest(db, """{"simulateFailure":"perhaps"}""");
        await db.SaveChangesAsync();
        var unit = new RecordingAuditedUnitOfWork();
        var service = CreateService(db, allowAuthz: true, unit, TestLaunchInputs.For(new HelloWorldModule()));

        Func<Task> act = async () => await service.RequestRetryAsync(new OperationRunId("r1"));

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*saved inputs no longer fit*name is required*simulateFailure*");
        (await db.OperationRuns.CountAsync()).Should().Be(1);
        unit.Staged.Should().BeEmpty("a refused retry records no request");
    }

    [Fact]
    public async Task RequestRetryAsync_RereadsValuesSavedAsText_AndDropsANameThatIsNoLongerAnInput()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "failed");
        SeedGreetRequest(db, """{"name":"Ada","simulateFailure":"false","removedSince":1}""");
        await db.SaveChangesAsync();
        var service = CreateService(db, allowAuthz: true, inputs: TestLaunchInputs.For(new HelloWorldModule()));

        var result = await service.RequestRetryAsync(new OperationRunId("r1"));

        var saved = (await db.WorkflowStartRequests.SingleAsync(x => x.RunId == result!.RunId!.Value)).ParametersJson;
        saved.Should().Contain("\"name\":\"Ada\"").And.Contain("\"simulateFailure\":false").And.NotContain("removedSince");
    }

    /// <summary>A scheduled run from before schedules kept inputs may lack a required value. A retry could only fail again.</summary>
    [Fact]
    public async Task RequestRetryAsync_AScheduledRunWithoutARequiredValue_IsRefusedAndNamesIt()
    {
        var db = NewDb();
        SeedTerminalRun(db, "r1", "i1", "failed");
        db.OperationRuns.Local.Single().ExecutionOrigin = RunExecutionOriginNames.Schedule;
        SeedGreetRequest(db, null);
        await db.SaveChangesAsync();
        var service = CreateService(db, allowAuthz: true, inputs: TestLaunchInputs.For(new HelloWorldModule()));

        var retry = async () => await service.RequestRetryAsync(new OperationRunId("r1"));

        await retry.Should().ThrowAsync<InvalidOperationException>().WithMessage("*saved inputs no longer fit*name is required*");
        (await db.WorkflowStartRequests.CountAsync()).Should().Be(1);
    }

    private static void SeedGreetRequest(AppertureDbContext db, string? parametersJson)
    {
        var request = SeedStartRequest(db, "r1", "i1", "failed");
        request.ProcedureId = "Sample.HelloWorld.procedures.greet";
        request.ParametersJson = parametersJson;
    }

    private static WorkflowRetryService CreateService(
        AppertureDbContext db,
        bool allowAuthz,
        RecordingAuditedUnitOfWork? unit = null,
        ILaunchInputService? inputs = null)
    {
        var definitionResolver = new StubDefinitionResolver(new WorkflowDefinition(
            WorkflowId,
            "HelloWorld",
            "Sample.HelloWorld",
            new[] { "Step1", "Step2" }));
        var dispatch = new WorkflowStartDispatchService(definitionResolver, new SqlWorkflowPersistence(db), db);
        IWorkflowRunRetryAuthorizationService authz = allowAuthz ? new AllowRetryAuthz() : new DenyRetryAuthz();
        return CreateService(db, dispatch, authz, unit ?? new RecordingAuditedUnitOfWork(), new RecordingAuditEventWriter(), inputs);
    }

    private static WorkflowRetryService CreateService(
        AppertureDbContext db,
        IWorkflowStartDispatchService dispatch,
        IWorkflowRunRetryAuthorizationService authz,
        RecordingAuditedUnitOfWork unit,
        RecordingAuditEventWriter events,
        ILaunchInputService? inputs = null) =>
        new(db, authz, dispatch, unit, events, new SignedIn(), inputs ?? TestLaunchInputs.For());

    private static void SeedTerminalRun(AppertureDbContext db, string runId, string instanceId, string status, string? resourceContextId = null)
    {
        db.WorkflowInstances.Add(new WorkflowInstanceEntity
        {
            Id = instanceId,
            DefinitionId = WorkflowId.Value,
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
            UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            Version = 1
        });

        db.OperationRuns.Add(new OperationRunEntity
        {
            Id = runId,
            WorkflowInstanceId = instanceId,
            DefinitionId = WorkflowId.Value,
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
            CompletedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            CorrelationKey = "corr-1",
            ResourceContextId = resourceContextId
        });
    }

    private static WorkflowStartRequestEntity SeedStartRequest(AppertureDbContext db, string runId, string instanceId, string status)
    {
        var entity = new WorkflowStartRequestEntity
        {
            RunId = runId,
            WorkflowInstanceId = instanceId,
            WorkflowDefinitionId = WorkflowId.Value,
            ParametersJson = "{\"foo\":\"bar\"}",
            IdempotencyKey = "idempotency-old",
            CorrelationId = "corr-1",
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
            Status = status,
            ClaimedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            ClaimedBy = "worker-a"
        };
        db.WorkflowStartRequests.Add(entity);
        return entity;
    }

    private static AppertureDbContext NewDb()
    {
        var opts = new DbContextOptionsBuilder<AppertureDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        return new AppertureDbContext(opts);
    }

    private sealed class StubDefinitionResolver : IWorkflowDefinitionResolver
    {
        private readonly WorkflowDefinition _definition;
        public StubDefinitionResolver(WorkflowDefinition definition) => _definition = definition;

        public ValueTask<WorkflowDefinition?> GetByIdAsync(WorkflowDefinitionId id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkflowDefinition?>(string.Equals(id.Value, _definition.Id.Value, StringComparison.Ordinal) ? _definition : null);
    }

    private sealed class NullDefinitionResolver : IWorkflowDefinitionResolver
    {
        public ValueTask<WorkflowDefinition?> GetByIdAsync(WorkflowDefinitionId id, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<WorkflowDefinition?>(null);
    }

    private sealed class AllowRetryAuthz : IWorkflowRunRetryAuthorizationService
    {
        public ValueTask EnsureCanRetryRunAsync(WorkflowDefinitionId workflowDefinitionId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class DenyRetryAuthz : IWorkflowRunRetryAuthorizationService
    {
        public ValueTask EnsureCanRetryRunAsync(WorkflowDefinitionId workflowDefinitionId, CancellationToken cancellationToken = default) =>
            throw new UnauthorizedAccessException("deny");
    }

    private sealed class SignedIn : IPrincipalContext
    {
        public ValueTask<IActor?> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IActor?>(new HumanActor(new ActorId("usr_unit_test_actor"), "test"));
    }
}

