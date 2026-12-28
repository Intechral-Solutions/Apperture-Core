using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Audit;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Governance;
using Apperture.Shared.Kernel;
using Apperture.UnitTests.Audit;
using FluentAssertions;
using Xunit;
using AuditEvent = Apperture.Core.Application.Audit.AuditEvent;
using static Apperture.UnitTests.Governance.AuthorizationEquivalenceFixtures;
using static Apperture.UnitTests.Governance.AuthorizationSeam;

namespace Apperture.UnitTests.Governance;

/// <summary>A10.3.3: the enforcer refuses with the messages callers know, and records each refused request once.</summary>
public sealed class AuthorizationEnforcerTests
{
    private const string Denied = "governance.authorization.denied";
    private static readonly PermissionDescriptor Standard = Perm("user.read", "User");
    private static readonly PermissionDescriptor Elevated = Perm("user.manage", "User");
    private static readonly PermissionDescriptor Critical = Perm("role.assign", "Role");

    private static AuthorizationRequirement Require(PermissionDescriptor permission) => new(permission, "Not authorized to do it.");

    private static Func<Task> Enforcing(AuthorizationSeam seam, AuthorizationRequirement requirement, CancellationToken token = default) =>
        () => seam.Enforcer.RequireAsync(requirement, token).AsTask();

    [Fact]
    public async Task A_met_requirement_returns_the_current_actor_and_records_nothing()
    {
        var seam = new AuthorizationSeam().Holding(Elevated);

        (await seam.Enforcer.RequireAsync(Require(Elevated))).Should().BeSameAs(seam.Current);
        (await seam.Enforcer.FindDenialAsync(Require(Elevated))).Should().BeNull();
        seam.Events.Written.Should().BeEmpty();
    }

    [Theory]
    [InlineData("user.manage", "User", "elevated")]
    [InlineData("role.assign", "Role", "critical")]
    public async Task A_denied_request_for_an_elevated_or_critical_permission_writes_exactly_one_row(string action, string type, string sensitivity)
    {
        var seam = new AuthorizationSeam();

        (await Enforcing(seam, Require(Perm(action, type))).Should().ThrowAsync<UnauthorizedAccessException>()).WithMessage("Not authorized to do it.");

        var (row, actor, bestEffort) = seam.Events.Written.Should().ContainSingle().Subject;
        row.Action.Should().Be(Denied);
        row.OutcomeCode.Should().Be(AuditOutcomeCodes.Denied);
        row.Target.Should().BeNull();
        row.Definition.WriteClass.Should().Be(AuditWriteClass.Attempt);
        row.Fields.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["permission"] = $"{action}@{type}:instance", ["sensitivity"] = sensitivity, ["reason"] = "not_granted",
        });
        actor.IsCurrentPrincipal.Should().BeTrue();
        bestEffort.Should().BeTrue("a refusal is never turned into a failure by its own audit row");
    }

    [Fact]
    public async Task A_denied_request_for_a_standard_permission_writes_nothing()
    {
        var seam = new AuthorizationSeam();

        await Enforcing(seam, Require(Standard)).Should().ThrowAsync<UnauthorizedAccessException>();

        seam.Events.Written.Should().BeEmpty();
        (await seam.Enforcer.FindDenialAsync(Require(Standard)))!.Event.Should().BeNull();
    }

    [Fact]
    public async Task Every_denied_request_is_recorded_with_no_throttle()
    {
        var seam = new AuthorizationSeam();
        for (var i = 0; i < 25; i++)
            await Enforcing(seam, Require(Critical)).Should().ThrowAsync<UnauthorizedAccessException>();

        seam.Events.Written.Should().HaveCount(25);
    }

    [Fact]
    public async Task Asking_never_records_whatever_the_answer_or_the_sensitivity()
    {
        var seam = new AuthorizationSeam(Flagged(Critical, Elevated)).Holding(Elevated);
        foreach (var permission in new[] { Critical, Elevated, Standard })
        {
            await seam.Evaluation.EvaluateAsync(new AuthorizationEvaluationContext(seam.Current!, permission, null));
            await seam.Evaluation.DecideAsync(new AuthorizationEvaluationContext(seam.Current!, permission, null));
            await seam.Authorization.EvaluateAsync(seam.Current!, permission, null);
            await seam.Authorization.DecideAsync(seam.Current!, permission, null);
        }

        seam.Events.Written.Should().BeEmpty();
    }

    [Theory]
    [InlineData(StrongAuthenticationErrorCodes.Required, "step_up_required")]
    [InlineData(StrongAuthenticationErrorCodes.Expired, "step_up_required")]
    [InlineData(StrongAuthenticationErrorCodes.NotConfigured, "step_up_not_configured")]
    public async Task A_missing_step_up_raises_the_strong_authentication_failure_and_is_recorded(string code, string reason)
    {
        var seam = new AuthorizationSeam(Flagged(Critical), FakeStrongAuthentication.Lacking(code)).Holding(Critical);
        // Even a requirement with its own refusal reports step-up as step-up, so the client can offer it.
        var requirement = Require(Critical) with { Refusal = () => new InvalidOperationException("own refusal") };

        var failure = (await Enforcing(seam, requirement).Should().ThrowAsync<StrongAuthenticationException>()).Which;

        failure.Code.Should().Be(code);
        failure.Message.Should().Be(StrongAuthenticationException.For(code).Message);
        seam.Events.Written.Should().ContainSingle().Which.Event.Fields["reason"].Should().Be(reason);
    }

    [Fact]
    public async Task Each_way_of_being_no_one_is_recorded_with_its_reason_and_an_honest_actor()
    {
        var anonymous = new AuthorizationSeam { Current = null };
        (await Enforcing(anonymous, Require(Critical)).Should().ThrowAsync<UnauthorizedAccessException>()).WithMessage("No authenticated actor.");
        Written(anonymous).Should().Be(("not_authenticated", AuditActor.Anonymous));

        var unresolved = new AuthorizationSeam { Resolves = false }.Holding(Critical);
        await Enforcing(unresolved, Require(Critical)).Should().ThrowAsync<UnauthorizedAccessException>();
        Written(unresolved).Should().Be(("unresolved_principal", AuditActor.CurrentPrincipal));

        var machine = new AuthorizationSeam { Current = new OtherActor(ActorKind.Machine) }.Holding(Critical);
        await Enforcing(machine, Require(Critical)).Should().ThrowAsync<UnauthorizedAccessException>();
        Written(machine).Should().Be(("unsupported_actor_kind", AuditActor.CurrentPrincipal));

        static (object?, AuditActor) Written(AuthorizationSeam seam)
        {
            var written = seam.Events.Written.Should().ContainSingle().Subject;
            return (written.Event.Fields["reason"], written.Actor);
        }
    }

    [Fact]
    public async Task The_row_names_the_catalogs_identity_and_nothing_the_request_supplied()
    {
        var seam = new AuthorizationSeam();
        var supplied = new string('x', 4000) + " <script>";

        await Enforcing(seam, Require(Perm("connection.create", "Connection", supplied))).Should().ThrowAsync<UnauthorizedAccessException>();

        seam.Events.Written.Should().ContainSingle().Which.Event.Fields["permission"].Should().Be("connection.create@Connection:instance");
    }

    [Fact]
    public async Task A_permission_the_catalog_does_not_define_is_recorded_without_a_sensitivity_and_a_long_one_is_cut()
    {
        var seam = new AuthorizationSeam();
        await Enforcing(seam, Require(Perm("not.registered", "Thing", new string('y', 500)))).Should().ThrowAsync<UnauthorizedAccessException>();

        var fields = seam.Events.Written.Should().ContainSingle().Which.Event.Fields;
        fields.Should().NotContainKey("sensitivity");
        ((string)fields["permission"]!).Should().StartWith("not.registered@Thing:y").And.HaveLength(AuditDetailSchema.MaxIdLength);
    }

    [Fact]
    public async Task A_failed_write_and_a_cancelled_request_leave_the_refusal_as_it_was()
    {
        var failing = new AuthorizationSeam();
        failing.Events.Fail = true;
        await Enforcing(failing, Require(Critical)).Should().ThrowAsync<UnauthorizedAccessException>();

        var seen = new List<CancellationToken>();
        var seam = new AuthorizationSeam();
        using var cancelled = new CancellationTokenSource();
        var enforcer = new AuthorizationEnforcer(seam, seam.Authorization, seam.Registry, new TokenRecorder(seen));
        await cancelled.CancelAsync();
        await FluentActions.Awaiting(() => enforcer.RequireAsync(Require(Critical), cancelled.Token).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        seen.Should().ContainSingle().Which.CanBeCanceled.Should().BeFalse("a caller cannot avoid the row by hanging up");
    }

    [Fact]
    public async Task A_denial_found_for_a_unit_is_described_but_not_written()
    {
        var seam = new AuthorizationSeam();

        var found = await seam.Enforcer.FindDenialAsync(Require(Critical));
        var decided = seam.Enforcer.Deny(Require(Critical), AuthorizationReason.NotGranted);

        found!.Event!.Action.Should().Be(Denied);
        found.Exception.Should().BeOfType<UnauthorizedAccessException>();
        decided.Event!.Fields.Should().BeEquivalentTo(found.Event.Fields);
        seam.Events.Written.Should().BeEmpty("the unit writes it once it has rolled back");
    }

    private sealed class TokenRecorder(List<CancellationToken> seen) : IAuditEventWriter
    {
        public Task WriteAsync(AuditEvent auditEvent, AuditActor actor, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<bool> TryWriteAsync(AuditEvent auditEvent, AuditActor actor, CancellationToken cancellationToken = default)
        {
            seen.Add(cancellationToken);
            return Task.FromResult(true);
        }
    }
}
