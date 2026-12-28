using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Audit;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Governance;
using Apperture.Shared.Kernel;
using Apperture.UnitTests.Audit;

namespace Apperture.UnitTests.Governance;

/// <summary>
/// The production enforcer over a test's own yes-or-no authorization fake, with the platform's real permission catalog, so a
/// service under test refuses and records exactly as it does in production.
/// </summary>
internal static class TestEnforcer
{
    public static IResourceDescriptorRegistry PlatformCatalog { get; } = BuildCatalog();

    public static IAuthorizationEnforcer Over(
        IPrincipalContext principal, IAuthorizationService authorization, IAuditEventWriter? events = null, IResourceDescriptorRegistry? registry = null) =>
        new AuthorizationEnforcer(principal, authorization, registry ?? PlatformCatalog, events ?? new RecordingAuditEventWriter());

    public static IAuthorizationEnforcer Over(
        IPrincipalContext principal, IAuthorizationEvaluationService evaluation, IAuditEventWriter? events = null) =>
        Over(principal, new ByContext(evaluation), events);

    private static InMemoryResourceDescriptorRegistry BuildCatalog()
    {
        var registry = new InMemoryResourceDescriptorRegistry();
        PlatformPermissionSeeder.Seed(registry);
        return registry;
    }

    /// <summary>Asks a context-shaped fake the question the service asks.</summary>
    private sealed class ByContext(IAuthorizationEvaluationService evaluation) : IAuthorizationService
    {
        public ValueTask<bool> EvaluateAsync(
            IActor actor, PermissionDescriptor permission, ResourceDescriptor? resource, IGovernedResourceIdentity? resourceIdentity = null, CancellationToken cancellationToken = default) =>
            evaluation.EvaluateAsync(new AuthorizationEvaluationContext(actor, permission, resource, resourceIdentity), cancellationToken);
    }
}
