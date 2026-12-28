using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Governance;
using Apperture.Core.Domain.Identity;
using Apperture.Shared.Kernel;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;
using static Apperture.UnitTests.Governance.AuthorizationSeam;

namespace Apperture.UnitTests.Governance;

/// <summary>
/// A10.3.2: a permission whose definition needs step-up is refused without it on every path that can allow it, and there is no
/// exemption. Each case is asked through the Boolean check, because a caller that knows nothing of step-up must be refused too.
/// </summary>
public sealed class StepUpEnforcementTests
{
    // user.manage on User is on the administrator floor, so all three allow paths can grant it.
    private static readonly PermissionDescriptor Flag = Perm("user.manage", "User");

    public enum AllowPath
    {
        StoredGrant,
        AdministratorFloor,
        SessionMarker,
    }

    private static AuthorizationSeam On(AllowPath path, FakeStrongAuthentication strong, IResourceDescriptorRegistry registry)
    {
        var seam = new AuthorizationSeam(registry, strong);
        return path switch
        {
            AllowPath.StoredGrant => seam.Holding(Flag),
            AllowPath.AdministratorFloor => seam.AsPlatformAdministrator(),
            _ => Marked(seam),
        };

        static AuthorizationSeam Marked(AuthorizationSeam seam)
        {
            seam.Current = Person(marker: true);
            return seam;
        }
    }

    private static ValueTask<bool> Allowed(AuthorizationSeam seam, PermissionDescriptor? permission = null, IActor? actor = null, ResourceDescriptor? resource = null) =>
        seam.Authorization.EvaluateAsync(actor ?? seam.Current!, permission ?? Flag, resource);

    [Theory]
    [CombinatorialPaths]
    public async Task A_flagged_permission_is_refused_without_step_up_on_every_allow_path(AllowPath path, string code)
    {
        var unflagged = On(path, FakeStrongAuthentication.Lacking(code), Catalog((Flag, PermissionSensitivity.Critical, false)));
        (await Allowed(unflagged)).Should().BeTrue("the path really does allow the permission when it is not flagged");

        var flagged = On(path, FakeStrongAuthentication.Lacking(code), Flagged(Flag));
        (await Allowed(flagged)).Should().BeFalse();
        (await flagged.Evaluation.EvaluateAsync(new AuthorizationEvaluationContext(flagged.Current!, Flag, null))).Should().BeFalse();
    }

    public sealed class CombinatorialPathsAttribute : Xunit.Sdk.DataAttribute
    {
        public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo testMethod) =>
            from path in Enum.GetValues<AllowPath>()
            from code in new[] { StrongAuthenticationErrorCodes.Required, StrongAuthenticationErrorCodes.Expired, StrongAuthenticationErrorCodes.NotConfigured }
            select new object[] { path, code };
    }

    [Theory]
    [InlineData(AllowPath.StoredGrant)]
    [InlineData(AllowPath.AdministratorFloor)]
    public async Task Recent_strong_authentication_satisfies_it(AllowPath path) =>
        (await Allowed(On(path, FakeStrongAuthentication.Satisfied(), Flagged(Flag)))).Should().BeTrue();

    [Fact]
    public async Task A_legacy_marker_session_never_satisfies_it_even_with_strong_authentication()
    {
        var seam = On(AllowPath.SessionMarker, FakeStrongAuthentication.Satisfied(), Flagged(Flag));

        var decision = await seam.Authorization.DecideAsync(seam.Current!, Flag, null);

        decision.Outcome.Should().Be(AuthorizationOutcome.StepUpRequired);
        decision.StepUpCode.Should().Be(StrongAuthenticationErrorCodes.Required);
        seam.Strong.Asked.Should().Be(0, "its claims are not consulted at all");
    }

    [Fact]
    public async Task Step_up_is_read_again_on_every_check()
    {
        var seam = On(AllowPath.StoredGrant, FakeStrongAuthentication.Satisfied(), Flagged(Flag));
        (await Allowed(seam)).Should().BeTrue();

        seam.Strong.Missing = StrongAuthenticationErrorCodes.Expired;
        (await Allowed(seam)).Should().BeFalse("an answer is not remembered past the assurance it rested on");
    }

    /// <summary>
    /// P-29: a check for an actor other than the current principal cannot use the current session's assurance. Every way of not
    /// being the current session is refused, with the session itself fully satisfied, and it is logged as an error.
    /// </summary>
    [Fact]
    public async Task A_flagged_permission_evaluated_for_any_actor_but_the_current_session_is_refused()
    {
        const string tenant = "11111111-1111-1111-1111-111111111111";
        const string oid = "22222222-2222-2222-2222-222222222222";
        var session = Person(source: IdentitySource.Entra, tenant: tenant, oid: oid);
        IActor[] others =
        [
            Person("user-2", source: IdentitySource.Entra, tenant: tenant, oid: oid),
            Person(source: IdentitySource.Local, tenant: tenant, oid: oid),
            Person(source: IdentitySource.Entra, tenant: oid, oid: oid),
            Person(source: IdentitySource.Entra, tenant: tenant, oid: tenant),
        ];

        foreach (var other in others)
        {
            var seam = new AuthorizationSeam(Flagged(Flag), FakeStrongAuthentication.Satisfied()) { Current = session }.Holding(Flag);
            (await Allowed(seam)).Should().BeTrue("the session itself is satisfied");
            (await Allowed(seam, actor: other)).Should().BeFalse();
            seam.Log.Levels.Should().ContainSingle().Which.Should().Be(LogLevel.Error);
        }
    }

    [Fact]
    public async Task An_actor_that_hides_the_marker_of_the_current_session_and_a_check_with_no_session_are_refused()
    {
        var hidden = new AuthorizationSeam(Flagged(Flag), FakeStrongAuthentication.Satisfied()) { Current = Person(marker: true) }.Holding(Flag);
        (await Allowed(hidden, actor: Person())).Should().BeFalse();

        var background = new AuthorizationSeam(Flagged(Flag), FakeStrongAuthentication.Satisfied()) { Current = null }.Holding(Flag);
        (await Allowed(background, actor: Person())).Should().BeFalse("a background job has no session to step up");
    }

    [Fact]
    public async Task An_unflagged_permission_is_still_evaluated_for_another_actor()
    {
        var seam = new AuthorizationSeam(Catalog((Flag, PermissionSensitivity.Critical, false))) { Current = null }.Holding(Flag);

        (await Allowed(seam, actor: Person())).Should().BeTrue();
        seam.Strong.Asked.Should().Be(0);
    }

    [Theory]
    [InlineData("secret.reveal", "Vault", "instance")]
    [InlineData("secret.reveal", "Vault", "vault:7")]
    [InlineData("SECRET.REVEAL", "vault", "instance")]
    [InlineData("secret.reveal", null, null)]
    public async Task The_flag_holds_whatever_scope_or_spelling_the_check_uses(string action, string? type, string? scope)
    {
        var defined = Perm("secret.reveal", "Vault");
        var asked = type is null ? new PermissionDescriptor(action) : Perm(action, type, scope!);
        var seam = new AuthorizationSeam(Flagged(defined)).Holding(defined, new PermissionDescriptor("secret.reveal"));
        var resource = scope is null ? null : new ResourceDescriptor("Vault", scope);

        (await Allowed(seam, asked, resource: resource)).Should().BeFalse();
        seam.Strong.Missing = null;
        (await Allowed(seam, asked, resource: resource)).Should().BeTrue("only step-up stood in the way");
    }

    [Fact]
    public async Task When_several_definitions_match_the_strictest_flag_and_sensitivity_apply()
    {
        var a = Perm("workflow.execute", "WorkflowInstance", "module:A");
        var b = Perm("workflow.execute", "WorkflowInstance", "module:B");
        var seam = new AuthorizationSeam(Catalog((a, PermissionSensitivity.Standard, false), (b, PermissionSensitivity.Critical, true))).Holding(a);

        var decision = await seam.Authorization.DecideAsync(seam.Current!, a, a.Resource);

        decision.Outcome.Should().Be(AuthorizationOutcome.StepUpRequired);
        decision.Sensitivity.Should().Be(PermissionSensitivity.Critical);
    }

    [Fact]
    public async Task A_flag_on_one_permission_does_not_touch_another()
    {
        var read = Perm("user.read", "User");
        var seam = new AuthorizationSeam(Catalog((Flag, PermissionSensitivity.Critical, true), (read, PermissionSensitivity.Standard, false))).Holding(Flag, read);

        (await Allowed(seam, read)).Should().BeTrue();
        (await Allowed(seam)).Should().BeFalse();
    }

    [Fact]
    public async Task A_permission_the_catalog_does_not_define_keeps_its_access_and_is_logged()
    {
        var unknown = Perm("not.registered", "Thing");
        var seam = new AuthorizationSeam(Flagged(Flag)).Holding(unknown);

        var decision = await seam.Authorization.DecideAsync(seam.Current!, unknown, null);

        decision.IsAllowed.Should().BeTrue("the catalog never decided access, and this change does not make it");
        decision.Sensitivity.Should().BeNull();
        seam.Log.Levels.Should().ContainSingle().Which.Should().Be(LogLevel.Warning);
    }
}
