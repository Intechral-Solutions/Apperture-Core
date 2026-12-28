using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Governance;
using Apperture.Core.Domain.Identity;
using Apperture.Shared.Kernel;
using FluentAssertions;
using Xunit;
using static Apperture.UnitTests.Governance.AuthorizationEquivalenceFixtures;
using static Apperture.UnitTests.Governance.AuthorizationSeam;

namespace Apperture.UnitTests.Governance;

/// <summary>The typed decision: a test for each reason, and the Boolean answers equal to it over every shape production asks.</summary>
public sealed class AuthorizationDecisionTests
{
    private static readonly PermissionDescriptor UserManage = Perm("user.manage", "User");

    private static ValueTask<AuthorizationDecision> Decide(AuthorizationSeam seam, PermissionDescriptor permission) =>
        seam.Evaluation.DecideAsync(new AuthorizationEvaluationContext(seam.Current!, permission, null));

    [Fact]
    public async Task An_allowed_check_has_no_reason_and_names_the_permission_and_its_sensitivity()
    {
        var decision = await Decide(new AuthorizationSeam().Holding(UserManage), UserManage);

        decision.Outcome.Should().Be(AuthorizationOutcome.Allowed);
        decision.IsAllowed.Should().BeTrue();
        decision.Reason.Should().Be(AuthorizationReason.None);
        decision.Permission.Should().Be(UserManage);
        decision.Sensitivity.Should().Be(PermissionSensitivity.Elevated);
        decision.StepUpCode.Should().BeNull();
    }

    [Fact]
    public async Task No_actor_is_not_authenticated() =>
        await Denied(new AuthorizationSeam { Current = null }.Holding(UserManage), AuthorizationReason.NotAuthenticated);

    [Fact]
    public async Task A_session_whose_link_is_gone_is_an_unresolved_principal_marker_or_not()
    {
        await Denied(new AuthorizationSeam { Resolves = false }.Holding(UserManage), AuthorizationReason.UnresolvedPrincipal);
        await Denied(new AuthorizationSeam { Resolves = false, Current = Person(marker: true) }, AuthorizationReason.UnresolvedPrincipal);
    }

    [Theory]
    [InlineData(ActorKind.Machine)]
    [InlineData(ActorKind.System)]
    [InlineData(ActorKind.RemoteInstance)]
    public async Task An_actor_that_is_not_a_person_is_an_unsupported_kind(ActorKind kind) =>
        await Denied(new AuthorizationSeam { Current = new OtherActor(kind) }.Holding(UserManage), AuthorizationReason.UnsupportedActorKind);

    [Fact]
    public async Task A_person_without_the_grant_is_not_granted() =>
        await Denied(new AuthorizationSeam().Holding(Perm("user.read", "User")), AuthorizationReason.NotGranted);

    private static async Task Denied(AuthorizationSeam seam, AuthorizationReason reason)
    {
        var decision = await Decide(seam, UserManage);
        decision.Outcome.Should().Be(AuthorizationOutcome.Denied);
        decision.IsAllowed.Should().BeFalse();
        decision.Reason.Should().Be(reason);
        decision.Permission.Should().Be(UserManage);
        decision.Sensitivity.Should().Be(PermissionSensitivity.Elevated, "a denial says how sensitive the permission is too");
        seam.Events.Written.Should().BeEmpty("asking records nothing");
    }

    [Theory]
    [InlineData(StrongAuthenticationErrorCodes.Required, AuthorizationReason.StepUpRequired)]
    [InlineData(StrongAuthenticationErrorCodes.Expired, AuthorizationReason.StepUpRequired)]
    [InlineData(StrongAuthenticationErrorCodes.NotConfigured, AuthorizationReason.StepUpNotConfigured)]
    public async Task A_held_permission_that_needs_step_up_says_so_and_keeps_the_strong_authentication_code(string code, AuthorizationReason reason)
    {
        var decision = await Decide(new AuthorizationSeam(Flagged(UserManage), FakeStrongAuthentication.Lacking(code)).Holding(UserManage), UserManage);

        decision.Outcome.Should().Be(AuthorizationOutcome.StepUpRequired);
        decision.IsAllowed.Should().BeFalse();
        decision.Reason.Should().Be(reason);
        decision.StepUpCode.Should().Be(code);
        decision.Sensitivity.Should().Be(PermissionSensitivity.Critical);
    }

    [Fact]
    public async Task A_permission_that_is_not_held_is_denied_without_asking_for_step_up()
    {
        var seam = new AuthorizationSeam(Flagged(UserManage));

        (await Decide(seam, UserManage)).Reason.Should().Be(AuthorizationReason.NotGranted, "stepping up would not help, so it is not suggested");
        seam.Strong.Asked.Should().Be(0);
    }

    [Theory]
    [InlineData(AuthorizationReason.None)]
    [InlineData(AuthorizationReason.StepUpRequired)]
    [InlineData(AuthorizationReason.StepUpNotConfigured)]
    public void A_denial_cannot_be_built_with_a_reason_that_does_not_deny(AuthorizationReason reason) =>
        FluentActions.Invoking(() => AuthorizationDecision.Deny(UserManage, reason)).Should().Throw<ArgumentOutOfRangeException>();

    [Fact]
    public void An_unset_outcome_is_a_denial() => default(AuthorizationOutcome).Should().Be(AuthorizationOutcome.Denied);

    /// <summary>
    /// A10.3.1. For every question production asks, every supplied target, every role shape and every kind of actor, under a catalog
    /// with and without step-up flags and a session with and without strong authentication: both Boolean services, and both
    /// decisions, give one answer; and it is what the role evaluator alone says, less what step-up withholds.
    /// </summary>
    [Fact]
    public async Task The_Boolean_answer_is_exactly_an_allowed_decision_over_the_production_corpus()
    {
        var platform = TestEnforcer.PlatformCatalog.GetPermissionDefinitions();
        var questions = ProductionAuthorizationCheckCorpus.Permissions()
            .Append(Perm("connection.read", "Connection")).Append(Perm("workflow.execute", "WorkflowInstance", "module:X")).Append(new PermissionDescriptor("user.read"))
            .Distinct()
            .Select(p => (Permission: p, Defined: platform.Any(d =>
                string.Equals(d.Identity.Action, p.Action, StringComparison.OrdinalIgnoreCase)
                && (p.Resource is null || string.Equals(d.Identity.Resource!.ResourceType, p.Resource.ResourceType, StringComparison.OrdinalIgnoreCase)))))
            .ToList();
        var allFlagged = new InMemoryResourceDescriptorRegistry();
        foreach (var definition in platform)
            allFlagged.RegisterPermission(definition with { RequiresStepUp = true });

        IActor?[] actors = [null, Person(), Person(marker: true), new OtherActor(ActorKind.Machine)];
        var roles = SingleRoleShapes().Where(s => s.Id is AdminRoleId or "role-custom-a").Select(s => s.TryBuild(out _)).OfType<Role>().ToList();
        var (asked, allowed, steppedUp) = (0, 0, 0);

        foreach (var (registry, flagged) in new (IResourceDescriptorRegistry, bool)[] { (TestEnforcer.PlatformCatalog, false), (allFlagged, true) })
        foreach (var strong in new[] { true, false })
        foreach (var actor in actors)
        foreach (var role in roles)
        {
            var seam = new AuthorizationSeam(registry, strong ? FakeStrongAuthentication.Satisfied() : FakeStrongAuthentication.Lacking()) { Current = actor };
            seam.Roles.Add(role);
            foreach (var (permission, defined) in questions)
            foreach (var target in Targets)
            {
                var context = new AuthorizationEvaluationContext(actor!, permission, target.Resource, target.Identity);
                var decision = await seam.Evaluation.DecideAsync(context);
                var held = await seam.Evaluator.EvaluateAsync(actor!, permission, target.Resource, target.Identity);

                var answers = new[]
                {
                    await seam.Evaluation.EvaluateAsync(context),
                    await seam.Authorization.EvaluateAsync(actor!, permission, target.Resource, target.Identity),
                    (await seam.Authorization.DecideAsync(actor!, permission, target.Resource, target.Identity)).IsAllowed,
                };
                var withheld = flagged && defined && (!strong || actor is HumanActor { IsBreakGlassSession: true });
                var expected = held && !withheld;

                if (answers.Any(a => a != decision.IsAllowed) || decision.IsAllowed != expected
                    || (decision.Reason == AuthorizationReason.None) != decision.IsAllowed)
                {
                    Assert.Fail($"{permission} on {target.Name} by {actor?.Kind.ToString() ?? "no one"} with {role.Id.Value}: decision {decision.Outcome}/{decision.Reason}, booleans {string.Join(",", answers)}, expected {expected}");
                }

                asked++;
                allowed += decision.IsAllowed ? 1 : 0;
                steppedUp += decision.Outcome == AuthorizationOutcome.StepUpRequired ? 1 : 0;
            }
        }

        asked.Should().BeGreaterThan(100_000);
        allowed.Should().BeGreaterThan(1_000, "the corpus must exercise both answers");
        steppedUp.Should().BeGreaterThan(1_000);
    }
}
