using Apperture.Core.Domain.Governance;
using Apperture.Shared.Kernel;

namespace Apperture.ControlPlane.Security;

/// <summary>
/// What an actor may do, as resolved from the actor itself: nothing (not a resolved human), everything (the legacy
/// break-glass session marker), or whatever an <see cref="EffectivePermissionSet"/> allows. The marker is a property of the
/// session, not of the user's roles, so it lives here and not in the set.
/// </summary>
public sealed class ActorAuthority
{
    private readonly EffectivePermissionSet? _set;

    private ActorAuthority(EffectivePermissionSet? set, bool isUnrestricted, AuthorizationReason denialReason = AuthorizationReason.NotGranted)
    {
        DenialReason = denialReason;
        _set = set;
        IsUnrestricted = isUnrestricted;
    }

    /// <summary>No one is authenticated: nothing is allowed.</summary>
    public static ActorAuthority NotAuthenticated { get; } = new(set: null, isUnrestricted: false, AuthorizationReason.NotAuthenticated);

    /// <summary>The actor is not a person: nothing is allowed.</summary>
    public static ActorAuthority UnsupportedActorKind { get; } = new(set: null, isUnrestricted: false, AuthorizationReason.UnsupportedActorKind);

    /// <summary>The session does not resolve to its user: nothing is allowed.</summary>
    public static ActorAuthority UnresolvedPrincipal { get; } = new(set: null, isUnrestricted: false, AuthorizationReason.UnresolvedPrincipal);

    /// <summary>A resolved legacy break-glass session: every check is allowed.</summary>
    public static ActorAuthority Unrestricted { get; } = new(set: null, isUnrestricted: true);

    /// <summary>Authority that is exactly what <paramref name="set"/> allows.</summary>
    public static ActorAuthority FromSet(EffectivePermissionSet set) => new(set, isUnrestricted: false);

    /// <summary>Why a check this authority does not allow is refused.</summary>
    public AuthorizationReason DenialReason { get; }

    /// <summary>True for a session that passes every check without consulting any role.</summary>
    public bool IsUnrestricted { get; }

    /// <summary>True for a session that passes every check, and for an actor assigned the Platform Administrator role.</summary>
    public bool HoldsPlatformAdministratorRole => IsUnrestricted || (_set is not null && _set.HoldsPlatformAdministratorRole);

    /// <summary>The evaluator's decision for these arguments.</summary>
    public bool Allows(PermissionDescriptor permission, ResourceDescriptor? resource, IGovernedResourceIdentity? resourceIdentity)
    {
        if (IsUnrestricted)
            return true;

        return _set is not null && _set.Allows(permission, resource, resourceIdentity);
    }

    /// <summary>True when the actor holds <paramref name="grant"/> (see <see cref="EffectivePermissionSet.Holds"/>).</summary>
    public bool Holds(PermissionDescriptor grant)
    {
        if (IsUnrestricted)
            return true;

        return _set is not null && _set.Holds(grant);
    }
}
