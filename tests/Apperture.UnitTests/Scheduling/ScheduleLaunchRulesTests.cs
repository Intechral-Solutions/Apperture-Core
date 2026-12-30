using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Audit;
using Apperture.Core.Application.Integration;
using Apperture.Core.Application.Scheduling;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Integration;
using Apperture.Core.Domain.Procedures;
using Apperture.Core.Domain.ResourceContexts;
using Apperture.Core.Domain.Scheduling;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Persistence.SqlServer;
using Apperture.Shared.Kernel;
using Apperture.UnitTests.ResourceContexts;
using FluentAssertions;
using Moq;
using Sample.HelloWorld;
using Unisa.CampusNexus.PaymentPlans;
using Xunit;

namespace Apperture.UnitTests.Scheduling;

/// <summary>
/// What must hold before a schedule may start a procedure later: the person may start it, and a run could start with these
/// inputs. Through the real schedule service, so that the actions that ask and those that do not are both shown.
/// </summary>
public sealed class ScheduleLaunchRulesTests
{
    private const string Greet = "Sample.HelloWorld.procedures.greet";
    private const string Workflow = "Sample.HelloWorld.HelloWorld";

    [Fact]
    public async Task A_new_schedule_is_saved_with_its_procedure_target_and_only_what_was_entered()
    {
        await using var rig = await Rig.CreateAsync();

        var created = await rig.Schedules.CreateScheduleAsync(rig.New(inputs: """{"name":"Ada","simulateFailure":"false"}"""));

        created.ProcedureId.Should().Be(Greet);
        created.Target.DefinitionId.Should().Be(Workflow);
        created.InputsJson.Should().Be("""{"name":"Ada","simulateFailure":false}""", "defaults and settings are looked up at each firing");
        var row = rig.Harness.AuditUnit.Single(AuditActionNames.ScheduleCreated);
        ((IEnumerable<string>)row.Fields["inputNames"]!).Should().Equal("name", "simulateFailure");
        System.Text.Json.JsonSerializer.Serialize(row.Fields).Should().NotContain("Ada");
    }

    [Theory]
    [InlineData(null, "is required")]
    [InlineData("""{"name":5}""", "must be text")]
    [InlineData("""{"name":"Ada","nmae":"x"}""", "'nmae' is not an input")]
    public async Task Inputs_that_no_run_could_start_with_are_refused_and_nothing_is_saved(string? inputs, string reason)
    {
        await using var rig = await Rig.CreateAsync();

        var create = () => rig.Schedules.CreateScheduleAsync(rig.New(inputs)).AsTask();

        (await create.Should().ThrowAsync<ScheduleInputException>()).Which.Message.Should().Contain(reason);
        rig.Harness.Db.ScheduleDefinitions.Should().BeEmpty();
        rig.Harness.AuditUnit.Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task Without_permission_to_start_it_a_schedule_cannot_be_created()
    {
        await using var rig = await Rig.CreateAsync();
        rig.MayStart = false;

        var create = () => rig.Schedules.CreateScheduleAsync(rig.New()).AsTask();

        await create.Should().ThrowAsync<ScheduleStartForbiddenException>();
        rig.Harness.Db.ScheduleDefinitions.Should().BeEmpty();
        rig.Harness.AuditUnit.Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task Without_permission_to_start_it_a_schedule_cannot_be_turned_on_or_given_other_inputs()
    {
        await using var rig = await Rig.CreateAsync();
        var schedule = await rig.Schedules.CreateScheduleAsync(rig.New(enabled: false));
        rig.MayStart = false;
        rig.Harness.AuditUnit.Operations.Clear();

        foreach (var change in new Func<Task>[]
        {
            () => rig.Schedules.EnableAsync(schedule.Id).AsTask(),
            () => rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Enabled: true)).AsTask(),
            () => rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Inputs: Named("Bob"))).AsTask(),
        })
        {
            await change.Should().ThrowAsync<ScheduleStartForbiddenException>();
        }

        (await rig.Schedules.GetDefinitionAsync(schedule.Id)).Should().BeEquivalentTo(schedule);
        rig.Harness.AuditUnit.Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task Without_that_permission_a_schedule_can_still_be_renamed_retimed_turned_off_and_deleted()
    {
        await using var rig = await Rig.CreateAsync();
        var schedule = await rig.Schedules.CreateScheduleAsync(rig.New());
        rig.MayStart = false;

        await rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Name: "Renamed", RecurrenceExpression: "5 4 * * *"));
        await rig.Schedules.DisableAsync(schedule.Id);
        await rig.Schedules.DeleteScheduleAsync(schedule.Id);

        rig.Harness.Db.ScheduleDefinitions.Should().BeEmpty();
    }

    [Fact]
    public async Task A_changed_and_a_removed_input_are_saved_and_only_their_names_are_recorded()
    {
        await using var rig = await Rig.CreateAsync();
        var schedule = await rig.Schedules.CreateScheduleAsync(rig.New("""{"name":"Ada","simulateFailure":true}"""));
        rig.Harness.AuditUnit.Operations.Clear();

        var updated = await rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Inputs: new Dictionary<string, object?> { ["name"] = "Bob", ["simulateFailure"] = null }));

        updated.InputsJson.Should().Be("""{"name":"Bob"}""");
        var row = rig.Harness.AuditUnit.Single(AuditActionNames.ScheduleUpdated);
        ((IEnumerable<string>)row.Fields["changed"]!).Should().Equal("inputs");
        ((IEnumerable<string>)row.Fields["inputNames"]!).Should().Equal("name", "simulateFailure");
        System.Text.Json.JsonSerializer.Serialize(row.Fields).Should().NotContain("Bob").And.NotContain("Ada");
    }

    /// <summary>Two people open the same schedule and each change another input. Neither undoes the other.</summary>
    [Fact]
    public async Task An_input_that_is_not_named_stays_as_someone_else_left_it()
    {
        await using var rig = await Rig.CreateAsync();
        var schedule = await rig.Schedules.CreateScheduleAsync(rig.New("""{"name":"Ada","simulateFailure":false}"""));

        await rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Inputs: new Dictionary<string, object?> { ["simulateFailure"] = true }));
        var updated = await rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Inputs: Named("Bob")));

        updated.InputsJson.Should().Be("""{"name":"Bob","simulateFailure":true}""");
        (await rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Inputs: new Dictionary<string, object?>()))).InputsJson.Should().Be(updated.InputsJson);
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("{")]
    public async Task A_schedule_with_damaged_inputs_can_be_corrected_and_turned_off_but_not_on(string damaged)
    {
        await using var rig = await Rig.CreateAsync();
        var schedule = await rig.Schedules.CreateScheduleAsync(rig.New());
        (await rig.Harness.Db.ScheduleDefinitions.FindAsync(schedule.Id.Value))!.InputsJson = damaged;
        await rig.Harness.Db.SaveChangesAsync();

        await rig.Schedules.DisableAsync(schedule.Id);
        await rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Name: "Renamed"));
        var enable = () => rig.Schedules.EnableAsync(schedule.Id).AsTask();
        (await enable.Should().ThrowAsync<ScheduleInputException>()).Which.Message.Should().Contain("cannot be read");

        var corrected = await rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Inputs: Named("Bob"), Enabled: true));

        corrected.InputsJson.Should().Be("""{"name":"Bob"}""");
        corrected.Enabled.Should().BeTrue();
    }

    /// <summary>Damaged inputs have no names to compare, so clearing them must not count as changing nothing.</summary>
    [Fact]
    public async Task Damaged_inputs_can_be_cleared_when_the_procedure_needs_none()
    {
        await using var rig = await Rig.CreateAsync(new UnisaCampusNexusPaymentPlansModule());
        var schedule = await rig.Schedules.CreateScheduleAsync(rig.New(inputs: null) with { ProcedureId = rig.Procedures[0].Id });
        (await rig.Harness.Db.ScheduleDefinitions.FindAsync(schedule.Id.Value))!.InputsJson = "[1]";
        await rig.Harness.Db.SaveChangesAsync();

        var cleared = await rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Inputs: new Dictionary<string, object?> { ["any"] = null }));

        cleared.InputsJson.Should().BeNull();
        rig.Harness.AuditUnit.Actions.Should().Contain(AuditActionNames.ScheduleUpdated);
    }

    [Fact]
    public async Task What_the_procedure_itself_asks_for_is_also_needed_to_schedule_it()
    {
        await using var rig = await Rig.CreateAsync();
        rig.MayStartProcedure = false;

        var create = () => rig.Schedules.CreateScheduleAsync(rig.New()).AsTask();

        await create.Should().ThrowAsync<ScheduleStartForbiddenException>();
        rig.Harness.Db.ScheduleDefinitions.Should().BeEmpty();
    }

    [Fact]
    public async Task The_same_inputs_again_change_nothing()
    {
        await using var rig = await Rig.CreateAsync();
        var schedule = await rig.Schedules.CreateScheduleAsync(rig.New());
        rig.Harness.AuditUnit.Operations.Clear();

        await rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(Inputs: Named("Ada")));

        rig.Harness.AuditUnit.Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task The_procedure_of_a_schedule_cannot_be_exchanged()
    {
        await using var rig = await Rig.CreateAsync();
        var schedule = await rig.Schedules.CreateScheduleAsync(rig.New());

        var change = () => rig.Schedules.PatchScheduleAsync(schedule.Id, new SchedulePatch(ProcedureId: "Sample.HelloWorld.procedures.opPing")).AsTask();

        (await change.Should().ThrowAsync<ScheduleInputException>()).Which.Message.Should().Contain("procedure of a schedule cannot be changed");
    }

    [Fact]
    public async Task When_several_procedures_start_the_target_one_must_be_named()
    {
        await using var rig = await Rig.CreateAsync(new UnisaCampusNexusPaymentPlansModule());
        var target = ScheduledTarget.For(ScheduledJobType.WorkflowExecution, rig.Procedures[0].TargetDefinitionId);

        var unnamed = () => rig.Schedules.CreateScheduleAsync(rig.New(inputs: null) with { ProcedureId = null, Target = target }).AsTask();
        var named = await rig.Schedules.CreateScheduleAsync(rig.New(inputs: null) with { ProcedureId = rig.Procedures[1].Id, Target = target });

        (await unnamed.Should().ThrowAsync<ScheduleInputException>()).Which.Message.Should()
            .Contain("Choose the procedure").And.Contain(rig.Procedures[0].DisplayName).And.Contain(rig.Procedures[1].DisplayName);
        named.ProcedureId.Should().Be(rig.Procedures[1].Id);
    }

    [Theory]
    [InlineData("no.such.procedure")]
    [InlineData("Unisa.CampusNexus.PaymentPlans.procedures.processDailyFiles")]
    public async Task A_procedure_that_the_integration_does_not_have_is_refused(string procedureId)
    {
        await using var rig = await Rig.CreateAsync();

        var create = () => rig.Schedules.CreateScheduleAsync(rig.New() with { ProcedureId = procedureId }).AsTask();

        await create.Should().ThrowAsync<ScheduleInputException>();
    }

    [Fact]
    public async Task A_new_schedule_for_work_that_no_procedure_starts_is_refused()
    {
        await using var rig = await Rig.CreateAsync();
        var target = ScheduledTarget.For(ScheduledJobType.WorkflowExecution, "Sample.HelloWorld.Undescribed");

        var create = () => rig.Schedules.CreateScheduleAsync(rig.New(inputs: null) with { ProcedureId = null, Target = target }).AsTask();

        (await create.Should().ThrowAsync<ScheduleInputException>()).Which.Message.Should().Contain("No procedure of this integration starts");
        rig.Harness.Db.ScheduleDefinitions.Should().BeEmpty();
    }

    private static Dictionary<string, object?> Named(string name) => new() { ["name"] = name };

    private sealed class Rig : IAsyncDisposable
    {
        public ResourceContextOwnershipTestHarness Harness { get; } = new();

        public SqlScheduleManagementService Schedules { get; private set; } = null!;

        public IReadOnlyList<ProcedureDefinition> Procedures { get; private set; } = [];

        public bool MayStart { get; set; } = true;

        /// <summary>Holds what the procedure asks for itself, besides permission to start its workflow or operation.</summary>
        public bool MayStartProcedure { get; set; } = true;

        private IntegrationId _integration = null!;
        private int _count;

        public static async Task<Rig> CreateAsync(IModule? module = null)
        {
            module ??= new HelloWorldModule();
            var rig = new Rig();
            var h = rig.Harness;
            var moduleId = module.GetManifest().Id;
            rig._integration = (await h.Integrations.CreateIntegrationAsync(
                new CreateIntegrationRequest("Scheduled", moduleId, ResourceContextId: ResourceContextIds.Shared))).Id;
            var procedures = new ProcedureRegistryService([new HelloWorldModule(), new UnisaCampusNexusPaymentPlansModule()]);
            rig.Procedures = [.. await procedures.GetByModuleAsync(moduleId)];
            var auth = new Mock<IProcedureStartAuthorizationService>();
            auth.Setup(a => a.EnsureCanStartTargetAsync(It.IsAny<ProcedureLaunchKind>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(() => rig.MayStart ? ValueTask.CompletedTask : throw new UnauthorizedAccessException("No."));
            auth.Setup(a => a.EnsureProcedurePermissionsAsync(It.IsAny<ProcedureDefinition>(), It.IsAny<CancellationToken>()))
                .Returns(() => rig.MayStartProcedure ? ValueTask.CompletedTask : throw new UnauthorizedAccessException("No."));
            var principal = new Mock<IPrincipalContext>();
            principal.Setup(p => p.GetCurrentActorAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Mock.Of<IActor>());
            rig.Schedules = new SqlScheduleManagementService(
                h.ScheduleRepository,
                Mock.Of<ISchedulerClaimOptions>(),
                TimeProvider.System,
                h.ResourceContexts,
                h.IntegrationRepository,
                h.Db,
                new SqlResourceOwnershipMutationGate(h.Db),
                principal.Object,
                new ScheduleLaunchRules(h.IntegrationRepository, procedures, auth.Object, TestLaunchInputs.For(module)),
                h.AuditUnit);
            h.AuditUnit.Operations.Clear();
            return rig;
        }

        public ScheduleDefinition New(string? inputs = """{"name":"Ada"}""", bool enabled = true) => new(
            new ScheduleId($"sch-{++_count}"), "Nightly", "0 0 * * *", "UTC", enabled, new ScheduledTarget(ScheduledJobType.WorkflowExecution, null), null, 1)
        {
            IntegrationId = _integration,
            ProcedureId = Greet,
            InputsJson = inputs,
        };

        public ValueTask DisposeAsync() => Harness.DisposeAsync();
    }
}
