using Apperture.Shared.Kernel;

namespace Apperture.Core.Domain.Governance;

/// <summary>What an authorization check answered.</summary>
public enum AuthorizationOutcome
{
    /// <summary>The check did not pass. The zero value, so an unset outcome never allows.</summary>
    Denied = 0,

    /// <summary>The actor may do it now.</summary>
    Allowed = 1,

    /// <summary>The actor holds the permission, but exercising it needs recent strong authentication this session does not have.</summary>
    StepUpRequired = 2,
}

/// <summary>Why an authorization check did not allow.</summary>
public enum AuthorizationReason
{
    /// <summary>Allowed: there is nothing to explain.</summary>
    None = 0,

    /// <summary>No one is authenticated.</summary>
    NotAuthenticated = 1,

    /// <summary>The session does not resolve to a user through the identity link it was issued through.</summary>
    UnresolvedPrincipal = 2,

    /// <summary>The actor is not a person. No other kind of actor is given authority.</summary>
    UnsupportedActorKind = 3,

    /// <summary>The actor resolved, and nothing it holds grants the permission on the target.</summary>
    NotGranted = 4,

    /// <summary>The permission needs recent strong authentication, which this session does not have.</summary>
    StepUpRequired = 5,

    /// <summary>The permission needs recent strong authentication, and this installation has no usable way to provide it.</summary>
    StepUpNotConfigured = 6,
}

/// <summary>
/// The typed answer of an authorization check: the outcome, the reason when it is not allowed, and the permission that was
/// asked for. The Boolean checks answer exactly <see cref="IsAllowed"/>. The reason explains a refusal inside the platform (the
/// interface can offer step-up, an audit row can say why); an API caller who is denied still receives the generic answer.
/// </summary>
public sealed record AuthorizationDecision
{
    private AuthorizationDecision(
        AuthorizationOutcome outcome,
        AuthorizationReason reason,
        PermissionDescriptor permission,
        PermissionSensitivity? sensitivity,
        string? stepUpCode)
    {
        Outcome = outcome;
        Reason = reason;
        Permission = permission;
        Sensitivity = sensitivity;
        StepUpCode = stepUpCode;
    }

    public AuthorizationOutcome Outcome { get; }

    public AuthorizationReason Reason { get; }

    /// <summary>The permission that was asked for, as it was asked for.</summary>
    public PermissionDescriptor Permission { get; }

    /// <summary>How sensitive the catalog says the permission is, or null when the catalog does not define it.</summary>
    public PermissionSensitivity? Sensitivity { get; }

    /// <summary>
    /// The stable strong-authentication code when the outcome is <see cref="AuthorizationOutcome.StepUpRequired"/>, otherwise null.
    /// It separates an expired step-up from one that never happened, which the reason does not.
    /// </summary>
    public string? StepUpCode { get; }

    public bool IsAllowed => Outcome == AuthorizationOutcome.Allowed;

    public static AuthorizationDecision Allow(PermissionDescriptor permission, PermissionSensitivity? sensitivity = null) =>
        new(AuthorizationOutcome.Allowed, AuthorizationReason.None, permission, sensitivity, stepUpCode: null);

    /// <summary>A refusal. <paramref name="reason"/> must be one that denies: not none, and not a step-up reason.</summary>
    public static AuthorizationDecision Deny(PermissionDescriptor permission, AuthorizationReason reason, PermissionSensitivity? sensitivity = null)
    {
        if (reason is not (AuthorizationReason.NotAuthenticated or AuthorizationReason.UnresolvedPrincipal
            or AuthorizationReason.UnsupportedActorKind or AuthorizationReason.NotGranted))
        {
            throw new ArgumentOutOfRangeException(nameof(reason), reason, "A denial needs a reason that denies.");
        }

        return new(AuthorizationOutcome.Denied, reason, permission, sensitivity, stepUpCode: null);
    }

    /// <summary>The permission is held, but the session has not satisfied strong authentication.</summary>
    /// <param name="permission">The permission that was asked for.</param>
    /// <param name="stepUpCode">The strong-authentication code the caller is given.</param>
    /// <param name="notConfigured">True when the installation has no usable way to step up.</param>
    /// <param name="sensitivity">How sensitive the catalog says the permission is.</param>
    public static AuthorizationDecision RequireStepUp(
        PermissionDescriptor permission, string stepUpCode, bool notConfigured, PermissionSensitivity? sensitivity = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepUpCode);
        return new(
            AuthorizationOutcome.StepUpRequired,
            notConfigured ? AuthorizationReason.StepUpNotConfigured : AuthorizationReason.StepUpRequired,
            permission,
            sensitivity,
            stepUpCode);
    }
}
