using Apperture.ControlPlane.Security;
using Apperture.Core.Application;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Governance;
using Apperture.Core.Domain.Identity;
using Apperture.Shared.Kernel;
using Apperture.UnitTests.Audit;
using Microsoft.Extensions.Logging;

namespace Apperture.UnitTests.Governance;

/// <summary>
/// The production authorization chain over in-memory roles: the role evaluator, the seam that enforces step-up, the evaluation
/// service and the enforcer. Only the roles, the session and its strong authentication are supplied by the test.
/// </summary>
internal sealed class AuthorizationSeam : IPrincipalContext, IPrincipalToUserResolver, IRoleProvider
{
    public const string UserId = "user-1";

    public AuthorizationSeam(IResourceDescriptorRegistry? registry = null, FakeStrongAuthentication? strong = null)
    {
        Registry = registry ?? TestEnforcer.PlatformCatalog;
        Strong = strong ?? FakeStrongAuthentication.Lacking();
        Evaluator = new RbacAuthorizationPolicyEvaluator(this, this, new ScopeContainmentEvaluator());
        Authorization = new DelegatingAuthorizationService(Evaluator, Registry, this, Strong, Log);
        Evaluation = new AuthorizationEvaluationService(Authorization);
        Enforcer = new AuthorizationEnforcer(this, Authorization, Registry, Events);
    }

    public IResourceDescriptorRegistry Registry { get; }
    public FakeStrongAuthentication Strong { get; }
    public RbacAuthorizationPolicyEvaluator Evaluator { get; }
    public DelegatingAuthorizationService Authorization { get; }
    public AuthorizationEvaluationService Evaluation { get; }
    public AuthorizationEnforcer Enforcer { get; }
    public RecordingAuditEventWriter Events { get; } = new();
    public LevelLog Log { get; } = new();

    /// <summary>The session making the request, or null when no one is authenticated.</summary>
    public IActor? Current { get; set; } = Person();

    /// <summary>False when the session's identity link is gone.</summary>
    public bool Resolves { get; set; } = true;

    public List<Role> Roles { get; } = [];

    public static HumanActor Person(string id = UserId, bool marker = false, IdentitySource source = IdentitySource.Local, string? tenant = null, string? oid = null) =>
        new(new ActorId(id), id, source, marker, tenant, oid);

    public static PermissionDescriptor Perm(string action, string type, string scope = "instance") => new(action, new ResourceDescriptor(type, scope));

    public AuthorizationSeam Holding(params PermissionDescriptor[] grants)
    {
        Roles.Add(new Role(new RoleId("role-custom"), "Custom", null, grants, IsSystemRole: false));
        return this;
    }

    public AuthorizationSeam AsPlatformAdministrator()
    {
        // No stored grants: whatever it is allowed comes from the administrator floor alone.
        Roles.Add(new Role(new RoleId(BootstrapConstants.PlatformAdminRoleId), "Platform Administrator", null, [], IsSystemRole: true));
        return this;
    }

    /// <summary>A catalog holding the given permissions, each flagged for step-up.</summary>
    public static InMemoryResourceDescriptorRegistry Flagged(params PermissionDescriptor[] permissions) =>
        Catalog(permissions.Select(p => (p, PermissionSensitivity.Critical, true)).ToArray());

    public static InMemoryResourceDescriptorRegistry Catalog(params (PermissionDescriptor Permission, PermissionSensitivity Sensitivity, bool StepUp)[] entries)
    {
        var registry = new InMemoryResourceDescriptorRegistry();
        foreach (var (permission, sensitivity, stepUp) in entries)
            registry.RegisterPermission(TestPermissionDefinitions.For(permission, sensitivity: sensitivity) with { RequiresStepUp = stepUp });
        return registry;
    }

    ValueTask<IActor?> IPrincipalContext.GetCurrentActorAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Current);

    ValueTask<UserId?> IPrincipalToUserResolver.ResolveUserIdAsync(IActor actor, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Resolves ? new UserId(actor.Id.Value) : null);

    ValueTask<IReadOnlyList<Role>> IRoleProvider.GetRolesAsync(CancellationToken cancellationToken) => ValueTask.FromResult<IReadOnlyList<Role>>(Roles);

    ValueTask<Role?> IRoleProvider.GetRoleAsync(RoleId roleId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Roles.FirstOrDefault(r => r.Id == roleId));

    ValueTask<IReadOnlyList<Role>> IRoleProvider.GetRolesForUserAsync(UserId userId, CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<Role>>(Roles);

    internal sealed class LevelLog : ILogger<DelegatingAuthorizationService>
    {
        public List<LogLevel> Levels { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Levels.Add(logLevel);
    }
}
