using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Governance;
using Apperture.Shared.Kernel;
using Microsoft.Extensions.Logging;

namespace Apperture.ControlPlane.Security;

/// <summary>
/// The one place every authorization check passes through. The policy evaluator decides whether the actor holds the permission;
/// this service then enforces the permission's declared step-up (<see cref="PermissionDefinition.RequiresStepUp"/>) on whatever
/// allowed it: a stored grant, the administrator floor or a session marker. There is no exemption and no switch, and the
/// Boolean answer is false when step-up is missing, so a caller cannot leave a flag unenforced by not knowing about it.
/// </summary>
/// <remarks>
/// Strong authentication is a fact about the session making the current request. A check for anyone else cannot be satisfied by
/// it, so a flagged permission is refused for an actor that is not the current principal. A legacy break-glass session never
/// satisfies it either, whatever its claims say.
/// </remarks>
public sealed class DelegatingAuthorizationService : IAuthorizationService
{
    private readonly IAuthorizationPolicyEvaluator _policyEvaluator;
    private readonly IResourceDescriptorRegistry _registry;
    private readonly IPrincipalContext _principalContext;
    private readonly IStrongAuthenticationGate _strongAuthentication;
    private readonly ILogger<DelegatingAuthorizationService> _logger;

    public DelegatingAuthorizationService(
        IAuthorizationPolicyEvaluator policyEvaluator,
        IResourceDescriptorRegistry registry,
        IPrincipalContext principalContext,
        IStrongAuthenticationGate strongAuthentication,
        ILogger<DelegatingAuthorizationService> logger)
    {
        _policyEvaluator = policyEvaluator;
        _registry = registry;
        _principalContext = principalContext;
        _strongAuthentication = strongAuthentication;
        _logger = logger;
    }

    /// <inheritdoc />
    public async ValueTask<bool> EvaluateAsync(
        IActor actor,
        PermissionDescriptor permission,
        ResourceDescriptor? resource,
        IGovernedResourceIdentity? resourceIdentity = null,
        CancellationToken cancellationToken = default) =>
        (await DecideAsync(actor, permission, resource, resourceIdentity, cancellationToken).ConfigureAwait(false)).IsAllowed;

    /// <inheritdoc />
    public async ValueTask<AuthorizationDecision> DecideAsync(
        IActor actor,
        PermissionDescriptor permission,
        ResourceDescriptor? resource,
        IGovernedResourceIdentity? resourceIdentity = null,
        CancellationToken cancellationToken = default)
    {
        var held = await _policyEvaluator.DecideAsync(actor, permission, resource, resourceIdentity, cancellationToken).ConfigureAwait(false);
        var defined = PermissionDefinitionLookup.Find(_registry, permission);
        if (!held.IsAllowed)
            return AuthorizationDecision.Deny(permission, held.Reason, defined?.Sensitivity);

        if (defined is null)
        {
            // The catalog has nothing to say about it, so neither does step-up. A check for an undefined permission is a defect in
            // the caller or the catalog, and it must not pass unnoticed.
            _logger.LogWarning(
                "Allowed {PermissionAction} on {ResourceType}, which the permission catalog does not define; it has no declared sensitivity or step-up requirement.",
                permission.Action, permission.Resource?.ResourceType);
            return AuthorizationDecision.Allow(permission);
        }

        if (!defined.RequiresStepUp)
            return AuthorizationDecision.Allow(permission, defined.Sensitivity);

        var missing = await FindMissingStepUpAsync(actor, permission, cancellationToken).ConfigureAwait(false);
        return missing is null
            ? AuthorizationDecision.Allow(permission, defined.Sensitivity)
            : AuthorizationDecision.RequireStepUp(
                permission, missing, notConfigured: missing == StrongAuthenticationErrorCodes.NotConfigured, defined.Sensitivity);
    }

    /// <summary>Null when the current session has recent strong authentication; otherwise the code saying what is missing.</summary>
    private async ValueTask<string?> FindMissingStepUpAsync(IActor actor, PermissionDescriptor permission, CancellationToken cancellationToken)
    {
        var current = await _principalContext.GetCurrentActorAsync(cancellationToken).ConfigureAwait(false);
        if (!IsSameSession(actor, current))
        {
            _logger.LogError(
                "Refused {PermissionAction} on {ResourceType}: it requires step-up and was evaluated for an actor that is not the current principal.",
                permission.Action, permission.Resource?.ResourceType);
            return StrongAuthenticationErrorCodes.Required;
        }

        if (actor is IRecoveryAccessSession { IsRecoveryAccessSession: true })
            return StrongAuthenticationErrorCodes.Required;

        try
        {
            await _strongAuthentication.RequireRecentStrongAuthenticationAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (StrongAuthenticationException ex)
        {
            return ex.Code;
        }
    }

    /// <summary>
    /// The actor a caller passes is a snapshot of the current principal, not the same object. Everything that identifies the
    /// session has to match, so an actor built from anything else (another user, or this user without the marker) does not.
    /// </summary>
    private static bool IsSameSession(IActor actor, IActor? current)
    {
        if (current is null || actor.Kind != current.Kind || actor.Id != current.Id)
            return false;
        if (actor is HumanActor a && current is HumanActor b)
        {
            return a.IsBreakGlassSession == b.IsBreakGlassSession
                && a.PreferredIdentitySource == b.PreferredIdentitySource
                && string.Equals(a.TenantId, b.TenantId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.EntraObjectId, b.EntraObjectId, StringComparison.OrdinalIgnoreCase);
        }

        return actor.GetType() == current.GetType();
    }
}
