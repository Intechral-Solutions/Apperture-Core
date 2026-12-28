using Apperture.ControlPlane.Security;
using Apperture.ControlPlane.Security.AdministratorViability;
using Apperture.Core.Application;
using Apperture.Core.Application.AdministratorViability;
using Apperture.Core.Application.Audit;
using Apperture.Core.Application.Services;
using Apperture.UnitTests.AdministratorViability;
using Apperture.Core.Domain.Governance;
using Apperture.UnitTests.Audit;
using Apperture.Core.Domain.Identity;
using Apperture.Shared.Kernel;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Apperture.UnitTests.Governance;

public sealed class UserManagementServiceIdentityLinkTests
{
    [Fact]
    public async Task AddIdentityLinkAsync_when_link_already_on_same_user_is_idempotent()
    {
        var userId = new UserId("usr-same-link");
        var user = new User(
            userId,
            "Operator",
            [new IdentityLink(IdentitySource.Entra, "entra-oid-same", null)],
            [],
            false)
        { Username = "operator" };
        var repo = new InMemoryUserRepository(user);
        var service = NewService(repo);

        await service.AddIdentityLinkAsync(userId, IdentitySource.Entra, "entra-oid-same", CancellationToken.None);

        repo.IdentityLinkAddCount.Should().Be(0);
    }

    [Fact]
    public async Task AddIdentityLinkAsync_when_external_id_used_by_another_user_throws()
    {
        var targetId = new UserId("usr-target");
        var repo = new InMemoryUserRepository(
            new User(targetId, "Target", [new IdentityLink(IdentitySource.Local, "target-local", null)], [], false) { Username = "target-local" },
            new User(new UserId("usr-other"), "Other", [new IdentityLink(IdentitySource.Entra, "entra-oid-taken", null)], [], false) { Username = "usr-other" });
        var service = NewService(repo);

        Func<Task> act = async () =>
            await service.AddIdentityLinkAsync(targetId, IdentitySource.Entra, "entra-oid-taken", CancellationToken.None);

        var ex = await act.Should().ThrowAsync<IdentityLinkException>();
        ex.Which.Code.Should().Be(IdentityLinkErrorCodes.ExternalIdInUse);
    }

    [Fact]
    public async Task AddIdentityLinkAsync_rejects_a_second_entra_identity_on_the_same_user()
    {
        var userId = new UserId("usr-two-entra");
        var user = new User(
            userId,
            "Operator",
            [new IdentityLink(IdentitySource.Entra, FirstOid, DateTimeOffset.UtcNow)],
            [],
            false)
        { Username = "operator" };
        var repo = new InMemoryUserRepository(user);
        var service = NewService(repo, new StubEntraAssociation());

        Func<Task> act = async () =>
            await service.AddIdentityLinkAsync(userId, IdentitySource.Entra, SecondOid, CancellationToken.None);

        var ex = await act.Should().ThrowAsync<IdentityLinkException>();
        ex.Which.Code.Should().Be(IdentityLinkErrorCodes.EntraLinkAlreadyPresent);
        repo.IdentityLinkAddCount.Should().Be(0);
    }

    [Fact]
    public async Task AddIdentityLinkAsync_for_entra_persists_a_pending_link_with_tenant_metadata()
    {
        var userId = new UserId("usr-pending");
        var repo = new InMemoryUserRepository(
            new User(userId, "Operator", [new IdentityLink(IdentitySource.Local, "operator", null)], [], false) { Username = "operator" });
        var service = NewService(repo, new StubEntraAssociation());

        await service.AddIdentityLinkAsync(userId, IdentitySource.Entra, FirstOid, CancellationToken.None);

        var added = repo.AddedLinks.Should().ContainSingle().Subject;
        added.LastAuthenticatedAt.Should().BeNull();
        added.TenantId.Should().Be(TenantId);
    }

    [Fact]
    public async Task AddIdentityLinkAsync_rejects_entra_on_recovery_access()
    {
        var userId = new UserId("emerg-1");
        var repo = new InMemoryUserRepository(new User(
            userId,
            EmergencyAccessIdentity.DisplayName,
            [new IdentityLink(IdentitySource.Local, EmergencyAccessIdentity.LocalUsername, null)],
            [new RoleId(BootstrapConstants.PlatformAdminRoleId)],
            true)
        { Username = EmergencyAccessIdentity.LocalUsername });
        var service = NewService(repo, new StubEntraAssociation());

        Func<Task> act = async () =>
            await service.AddIdentityLinkAsync(userId, IdentitySource.Entra, FirstOid, CancellationToken.None);

        var ex = await act.Should().ThrowAsync<EmergencyAccessException>();
        ex.Which.Code.Should().Be(EmergencyAccessErrorCodes.UnsafeOperation);
        repo.IdentityLinkAddCount.Should().Be(0);
    }

    [Fact]
    public async Task AddIdentityLinkAsync_rejects_reserved_local_username()
    {
        var userId = new UserId("usr-ordinary");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Operator",
            [new IdentityLink(IdentitySource.Entra, FirstOid, DateTimeOffset.UtcNow)],
            [],
            false)
        { Username = "usr-ordinary" });
        var service = NewService(repo);

        Func<Task> act = async () =>
            await service.AddIdentityLinkAsync(userId, IdentitySource.Local, "  BreakGlass  ", CancellationToken.None);

        var ex = await act.Should().ThrowAsync<EmergencyAccessException>();
        ex.Which.Code.Should().Be(EmergencyAccessErrorCodes.ReservedUsername);
        repo.IdentityLinkAddCount.Should().Be(0);
    }

    [Fact]
    public async Task AddIdentityLinkAsync_local_link_must_use_the_users_username()
    {
        var userId = new UserId("usr-entra-only");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Jane Doe",
            [new IdentityLink(IdentitySource.Entra, FirstOid, DateTimeOffset.UtcNow)],
            [],
            false)
        { Username = "jane.doe" });
        var service = NewService(repo);

        Func<Task> mismatch = async () =>
            await service.AddIdentityLinkAsync(userId, IdentitySource.Local, "jane", CancellationToken.None);

        (await mismatch.Should().ThrowAsync<UsernameException>()).Which.Code.Should().Be(UsernameErrorCodes.Mismatch);
        repo.IdentityLinkAddCount.Should().Be(0);

        await service.AddIdentityLinkAsync(userId, IdentitySource.Local, "  Jane.Doe ", CancellationToken.None);

        repo.AddedLinks.Should().ContainSingle(l => l.Source == IdentitySource.Local && l.ExternalId == "jane.doe");
    }

    // Whether an administrator can really sign in (a pending Microsoft link is not a path, a proven one is only while Microsoft
    // sign-in works) is decided by the shared guard and proven against real credentials and links on SQL Server. These cases show
    // what the service does with the guard's answer.

    [Fact]
    public async Task RemoveIdentityLinkAsync_is_a_typed_409_conflict_when_the_guard_finds_no_one_left_able_to_sign_in()
    {
        var userId = new UserId("usr-last-admin");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Only admin",
            [
                new IdentityLink(IdentitySource.Local, "operator", DateTimeOffset.UtcNow),
                new IdentityLink(IdentitySource.Entra, FirstOid, LastAuthenticatedAt: null, TenantId: TenantId)
            ],
            [new RoleId(BootstrapConstants.PlatformAdminRoleId)],
            false)
        { Username = "operator" });
        var audit = new AuditRecording();
        var gate = new RecordingGate();
        var service = NewService(
            repo,
            new StubEntraAssociation(),
            audit,
            FakeViability.Scripted(gate, ViabilityTestData.Same([userId.Value], [userId.Value]), ViabilityTestData.Same([])));

        Func<Task> act = async () =>
            await service.RemoveIdentityLinkAsync(userId, IdentitySource.Local, "operator", CancellationToken.None);

        var ex = await act.Should().ThrowAsync<GovernanceConflictException>();
        ex.Which.Code.Should().Be(GovernanceConflictCodes.LastViableSignInMethod);
        ex.Which.Message.Should().Contain("sign-in method", "the refusal says what to fix");
        gate.Acquired.Should().Be(1);
        audit.Actions.Should().Equal(AuditActionNames.BlockedLastAdminLinkRemoved);
    }

    [Fact]
    public async Task RemoveIdentityLinkAsync_of_an_entra_link_is_guarded_too()
    {
        var userId = new UserId("usr-entra-only-admin");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Only admin",
            [
                new IdentityLink(IdentitySource.Local, "operator", DateTimeOffset.UtcNow),
                new IdentityLink(IdentitySource.Entra, FirstOid, DateTimeOffset.UtcNow, TenantId)
            ],
            [new RoleId(BootstrapConstants.PlatformAdminRoleId)],
            false)
        { Username = "operator" });
        var audit = new AuditRecording();
        var service = NewService(
            repo,
            new StubEntraAssociation(),
            audit,
            FakeViability.Scripted(new RecordingGate(), ViabilityTestData.Same([userId.Value]), ViabilityTestData.Same([])));

        Func<Task> act = async () =>
            await service.RemoveIdentityLinkAsync(userId, IdentitySource.Entra, FirstOid, CancellationToken.None);

        (await act.Should().ThrowAsync<GovernanceConflictException>()).Which.Code.Should().Be(GovernanceConflictCodes.LastViableSignInMethod);
        audit.Actions.Should().Equal(AuditActionNames.BlockedLastAdminLinkRemoved);
    }

    [Fact]
    public async Task RemoveIdentityLinkAsync_names_the_fallback_when_only_the_entra_independent_path_would_be_lost()
    {
        var userId = new UserId("usr-fallback");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Admin",
            [new IdentityLink(IdentitySource.Local, "operator", DateTimeOffset.UtcNow), new IdentityLink(IdentitySource.Entra, FirstOid, DateTimeOffset.UtcNow, TenantId)],
            [new RoleId(BootstrapConstants.PlatformAdminRoleId)],
            false)
        { Username = "operator" });
        var service = NewService(
            repo,
            new StubEntraAssociation(),
            new AuditRecording(),
            FakeViability.Scripted(
                new RecordingGate(),
                ViabilityTestData.Same([userId.Value], [userId.Value], recoveryHealthy: false),
                ViabilityTestData.Same([userId.Value], [], recoveryHealthy: false)));

        Func<Task> act = async () =>
            await service.RemoveIdentityLinkAsync(userId, IdentitySource.Local, "operator", CancellationToken.None);

        (await act.Should().ThrowAsync<GovernanceConflictException>()).Which.Code.Should().Be(GovernanceConflictCodes.EntraIndependentFallbackRequired);
    }

    [Fact]
    public async Task RemoveIdentityLinkAsync_fails_closed_when_the_configuration_cannot_be_established()
    {
        var userId = new UserId("usr-unknown-config");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Admin",
            [new IdentityLink(IdentitySource.Local, "operator", DateTimeOffset.UtcNow), new IdentityLink(IdentitySource.Entra, FirstOid, DateTimeOffset.UtcNow, TenantId)],
            [new RoleId(BootstrapConstants.PlatformAdminRoleId)],
            false)
        { Username = "operator" });
        var untrusted = new ConfigurationTrust(ConfigurationTrustLevel.Unknown, ConfigurationTrustLevel.Trusted, ["LocalAuth:Enabled is missing."]);
        var audit = new AuditRecording();
        var service = NewService(
            repo,
            new StubEntraAssociation(),
            audit,
            FakeViability.Scripted(new RecordingGate(), ViabilityTestData.Same([userId.Value], trust: untrusted)));

        Func<Task> act = async () =>
            await service.RemoveIdentityLinkAsync(userId, IdentitySource.Local, "operator", CancellationToken.None);

        (await act.Should().ThrowAsync<GovernanceConflictException>()).Which.Code.Should().Be(GovernanceConflictCodes.AdministratorViabilityUnavailable);
    }

    [Fact]
    public async Task RemoveIdentityLinkAsync_that_leaves_an_administrator_able_to_sign_in_is_allowed_and_recorded()
    {
        var userId = new UserId("usr-last-admin-proven");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Only admin",
            [
                new IdentityLink(IdentitySource.Local, "operator", DateTimeOffset.UtcNow),
                new IdentityLink(IdentitySource.Entra, FirstOid, DateTimeOffset.UtcNow, TenantId)
            ],
            [new RoleId(BootstrapConstants.PlatformAdminRoleId)],
            false)
        { Username = "operator" });
        var audit = new AuditRecording();
        var service = NewService(
            repo,
            new StubEntraAssociation(),
            audit,
            // Recovery Access is healthy, so losing the Entra-independent path is allowed (the IAM-3 transition rule), and the proven
            // Entra link keeps the administrator able to sign in.
            FakeViability.Scripted(
                new RecordingGate(),
                ViabilityTestData.Same([userId.Value], [userId.Value], recoveryHealthy: true),
                ViabilityTestData.Same([userId.Value], recoveryHealthy: true)));

        Func<Task> act = async () =>
            await service.RemoveIdentityLinkAsync(userId, IdentitySource.Local, "operator", CancellationToken.None);

        await act.Should().NotThrowAsync();
        audit.Actions.Should().Equal(AuditActionNames.IdentityLinkRemoved);
    }

    [Fact]
    public async Task RemoveIdentityLinkAsync_with_no_such_link_is_a_silent_no_op_that_never_reads_the_viability_state()
    {
        var userId = new UserId("usr-no-link");
        var repo = new InMemoryUserRepository(new User(
            userId, "Admin", [new IdentityLink(IdentitySource.Local, "operator", DateTimeOffset.UtcNow)], [new RoleId(BootstrapConstants.PlatformAdminRoleId)], false)
        { Username = "operator" });
        var audit = new AuditRecording();
        var reads = new ScriptedViabilityReads(ViabilityTestData.Same([userId.Value]));
        var service = NewService(repo, null, audit, new AdministratorViabilityCoordinator(new RecordingGate(), reads));

        await service.RemoveIdentityLinkAsync(userId, IdentitySource.Entra, FirstOid, CancellationToken.None);

        audit.Actions.Should().BeEmpty("a request that changes nothing records nothing");
        reads.Reads.Should().Be(0, "the no-op is decided before the invariants (P-9)");
    }

    [Fact]
    public async Task A_busy_gate_is_not_a_refusal_and_writes_no_audit_row()
    {
        var userId = new UserId("usr-busy");
        var repo = new InMemoryUserRepository(new User(
            userId, "Admin", [new IdentityLink(IdentitySource.Local, "operator", DateTimeOffset.UtcNow), new IdentityLink(IdentitySource.Entra, FirstOid, DateTimeOffset.UtcNow, TenantId)], [], false)
        { Username = "operator" });
        var audit = new AuditRecording();
        var gate = new RecordingGate { Fail = new PlatformAdministratorSetBusyException(PlatformAdministratorSetLockOutcome.TimedOut) };
        var service = NewService(repo, null, audit, FakeViability.Scripted(gate));

        Func<Task> act = async () =>
            await service.RemoveIdentityLinkAsync(userId, IdentitySource.Entra, FirstOid, CancellationToken.None);

        await act.Should().ThrowAsync<PlatformAdministratorSetBusyException>();
        audit.Actions.Should().BeEmpty();
    }

    private const string FirstOid = "33333333-3333-3333-3333-333333333333";
    private const string SecondOid = "44444444-4444-4444-4444-444444444444";
    private const string TenantId = "11111111-1111-1111-1111-111111111111";

    private static UserManagementService NewService(
        InMemoryUserRepository repo,
        IEntraIdentityAssociationService? entraAssociation = null,
        AuditRecording? audit = null,
        IAdministratorViabilityCoordinator? viability = null)
    {
        audit ??= new AuditRecording();
        return new(
            new StubPrincipalContext(),
            new StubPrincipalToUserResolver(),
            TestEnforcer.Over(new StubPrincipalContext(), new AllowUserManageAuth(), audit),
            repo,
            new StubRoleRepository(0),
            new InMemoryResourceDescriptorRegistry(),
            new StubLocalCredentialRepository(),
            new StubPasswordHasher(),
            Options.Create(new LocalAuthOptions()),
            entraAssociation,
            auditedUnitOfWork: audit,
            auditEvents: audit,
            viability: viability ?? FakeViability.Inert());
    }

    /// <summary>Stands in for the real association service: pending link with active-registration tenant.</summary>
    private sealed class StubEntraAssociation : IEntraIdentityAssociationService
    {
        public ValueTask<EntraAssociationOutcome> CompleteSignInAsync(EntraIdentityAssertion assertion, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(EntraAssociationOutcome.Failure(EntraLinkFailureCodes.AccountNotLinked));

        public ValueTask<EntraAssociationOutcome> CompleteLinkAsync(UserId initiatingUserId, EntraIdentityAssertion assertion, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(EntraAssociationOutcome.Success(initiatingUserId));

        public ValueTask<IdentityLink> BuildPendingAdminLinkAsync(string objectId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new IdentityLink(
                IdentitySource.Entra,
                objectId.Trim().ToLowerInvariant(),
                LastAuthenticatedAt: null,
                TenantId: TenantId,
                RegistrationId: "reg-1",
                LinkedAt: DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AddIdentityLinkAsync_local_link_defaults_to_the_users_username_when_external_id_is_omitted(string? omitted)
    {
        var userId = new UserId("usr-entra-only");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Jane Doe",
            [new IdentityLink(IdentitySource.Entra, FirstOid, DateTimeOffset.UtcNow)],
            [],
            false)
        { Username = "jane.doe" });
        var service = NewService(repo);

        await service.AddIdentityLinkAsync(userId, IdentitySource.Local, omitted, CancellationToken.None);

        repo.AddedLinks.Should().ContainSingle(l => l.Source == IdentitySource.Local && l.ExternalId == "jane.doe");
    }

    [Fact]
    public async Task AddIdentityLinkAsync_omitted_local_external_id_does_not_add_a_second_local_link()
    {
        var userId = new UserId("usr-local");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Jane Doe",
            [new IdentityLink(IdentitySource.Local, "jane.doe", null)],
            [],
            false)
        { Username = "jane.doe" });
        var service = NewService(repo);

        await service.AddIdentityLinkAsync(userId, IdentitySource.Local, null, CancellationToken.None);

        repo.IdentityLinkAddCount.Should().Be(0);
    }

    [Fact]
    public async Task AddIdentityLinkAsync_a_different_local_name_is_refused_even_when_the_user_already_has_a_local_link()
    {
        var userId = new UserId("usr-local");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Jane Doe",
            [new IdentityLink(IdentitySource.Local, "jane.doe", null)],
            [],
            false)
        { Username = "jane.doe" });
        var service = NewService(repo);

        Func<Task> second = async () =>
            await service.AddIdentityLinkAsync(userId, IdentitySource.Local, "jane.other", CancellationToken.None);

        (await second.Should().ThrowAsync<UsernameException>()).Which.Code.Should().Be(UsernameErrorCodes.Mismatch);
        repo.IdentityLinkAddCount.Should().Be(0);
    }

    [Fact]
    public async Task AddIdentityLinkAsync_entra_link_still_requires_an_external_id()
    {
        var userId = new UserId("usr-local");
        var repo = new InMemoryUserRepository(new User(
            userId,
            "Jane Doe",
            [new IdentityLink(IdentitySource.Local, "jane.doe", null)],
            [],
            false)
        { Username = "jane.doe" });
        var service = NewService(repo);

        Func<Task> omitted = async () =>
            await service.AddIdentityLinkAsync(userId, IdentitySource.Entra, null, CancellationToken.None);

        (await omitted.Should().ThrowAsync<IdentityLinkException>()).Which.Code.Should().Be(IdentityLinkErrorCodes.InvalidEntraExternalId);
        repo.IdentityLinkAddCount.Should().Be(0);
    }

    private sealed class InMemoryUserRepository : IUserRepository
    {
        private readonly Dictionary<UserId, User> _users;

        public InMemoryUserRepository(params User[] users) =>
            _users = users.ToDictionary(u => u.Id);

        public int IdentityLinkAddCount { get; private set; }

        public List<IdentityLink> AddedLinks { get; } = [];

        public ValueTask<int> GetUserCountAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_users.Count);

        public ValueTask<User?> GetByIdAsync(UserId userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_users.GetValueOrDefault(userId));

        public ValueTask<(IReadOnlyList<User> Page, int TotalCount)> GetPageAsync(int skip, int take, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<(IReadOnlyList<User>, int)>((_users.Values.ToList(), _users.Count));

        public ValueTask<User?> GetByIdentityLinkAsync(IdentitySource source, string externalId, CancellationToken cancellationToken = default)
        {
            var match = _users.Values.FirstOrDefault(u =>
                u.IdentityLinks.Any(l => l.Source == source && l.ExternalId == externalId));
            return ValueTask.FromResult(match);
        }

        public ValueTask<User?> GetByIdentityLinkAsync(ProviderIdentityKey identity, CancellationToken cancellationToken = default)
        {
            var match = _users.Values.FirstOrDefault(u => u.IdentityLinks.Any(identity.Matches));
            return ValueTask.FromResult(match);
        }

        public ValueTask AddAsync(User user, CancellationToken cancellationToken = default)
        {
            _users[user.Id] = user;
            return ValueTask.CompletedTask;
        }

        public ValueTask UpdateAsync(User user, CancellationToken cancellationToken = default)
        {
            _users[user.Id] = user;
            return ValueTask.CompletedTask;
        }

        public ValueTask UpdateLastAuthenticatedAtAsync(IdentitySource source, string externalId, DateTimeOffset at, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask AddIdentityLinkAsync(UserId userId, IdentitySource source, string externalId, CancellationToken cancellationToken = default) =>
            AddIdentityLinkAsync(userId, new IdentityLink(source, externalId, null), cancellationToken);

        public ValueTask AddIdentityLinkAsync(UserId userId, IdentityLink link, CancellationToken cancellationToken = default)
        {
            IdentityLinkAddCount++;
            AddedLinks.Add(link);
            var user = _users[userId];
            var links = user.IdentityLinks.ToList();
            links.Add(link);
            _users[userId] = user with { IdentityLinks = links };
            return ValueTask.CompletedTask;
        }

        public ValueTask RemoveIdentityLinkAsync(UserId userId, IdentitySource source, string externalId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class AllowUserManageAuth : IAuthorizationService
    {
        public ValueTask<bool> EvaluateAsync(IActor actor, PermissionDescriptor permission, ResourceDescriptor? resource, IGovernedResourceIdentity? resourceIdentity = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(true);
    }

    private sealed class StubPrincipalContext : IPrincipalContext
    {
        public ValueTask<IActor?> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IActor?>(new HumanActor(new ActorId("admin"), "admin", isBreakGlassSession: false));
    }

    private sealed class StubPrincipalToUserResolver : IPrincipalToUserResolver
    {
        public ValueTask<UserId?> ResolveUserIdAsync(IActor actor, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<UserId?>(new UserId("admin"));
    }

    private sealed class StubRoleRepository : IRoleRepository
    {
        private readonly int _platformAdminAssignmentCount;

        public StubRoleRepository(int platformAdminAssignmentCount = 0) =>
            _platformAdminAssignmentCount = platformAdminAssignmentCount;

        public ValueTask<IReadOnlyList<Role>> GetAllAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Role>>([]);

        public ValueTask<Role?> GetAsync(RoleId roleId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<Role?>(null);

        public ValueTask<IReadOnlyList<Role>> GetForUserAsync(UserId userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<Role>>([]);

        public ValueTask<int> CountUserAssignmentsAsync(RoleId roleId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_platformAdminAssignmentCount);

        public ValueTask AssignToUserAsync(UserId userId, RoleId roleId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask RemoveFromUserAsync(UserId userId, RoleId roleId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask UpdatePermissionsAsync(RoleId roleId, IReadOnlyList<PermissionDescriptor> permissions, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class StubLocalCredentialRepository : ILocalCredentialRepository
    {
        public ValueTask<LocalCredentialData?> GetByUserIdAsync(UserId userId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<LocalCredentialData?>(null);

        public ValueTask SetPasswordAsync(UserId userId, string passwordHash, string salt, string algorithm, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask SetDisabledAsync(UserId userId, bool disabled, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    private sealed class StubPasswordHasher : ILocalPasswordHasher
    {
        public string AlgorithmName => "stub";
        public (string Hash, string Salt) HashPassword(string password) => ("h", "s");
        public bool VerifyPassword(string password, string hash, string salt) => true;
    }

}
