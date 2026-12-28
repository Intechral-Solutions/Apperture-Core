using Apperture.Core.Application.Audit;
using Apperture.Core.Domain.Governance;
using Apperture.Shared.Kernel;
using AuditEvent = Apperture.Core.Application.Audit.AuditEvent;

namespace Apperture.ControlPlane.Security;

/// <summary>What an operation needs before it may run, and what a caller who does not have it is told.</summary>
/// <param name="Permission">The permission the operation requires.</param>
/// <param name="RefusalMessage">The message of the <see cref="UnauthorizedAccessException"/> a denied caller causes.</param>
/// <param name="Resource">The target's descriptor, when the operation has a governed target.</param>
/// <param name="ResourceIdentity">The target's identity, when the operation has a governed target.</param>
public sealed record AuthorizationRequirement(
    PermissionDescriptor Permission,
    string RefusalMessage,
    ResourceDescriptor? Resource = null,
    IGovernedResourceIdentity? ResourceIdentity = null)
{
    /// <summary>
    /// Builds the refusal in place of <see cref="UnauthorizedAccessException"/>, for an operation whose callers already depend on
    /// their own exception. A missing step-up is never reported through it.
    /// </summary>
    public Func<Exception>? Refusal { get; init; }
}

/// <summary>A denied requirement: the exception to raise, and the row to record or null when the permission is Standard.</summary>
public sealed record AuthorizationDenial(AuditEvent? Event, Exception Exception);

/// <summary>
/// Enforces a permission for the current principal and records the refusal. It is the only writer of
/// <c>governance.authorization.denied</c>: each refused request leaves exactly one row when the permission is Elevated or
/// Critical, and none when it is Standard. Asking (<see cref="IAuthorizationEvaluationService"/>) never records.
/// </summary>
public interface IAuthorizationEnforcer
{
    /// <summary>
    /// Returns the current actor when the requirement is met. Otherwise records the refusal and throws:
    /// <see cref="Apperture.Core.Application.Services.StrongAuthenticationException"/> when only step-up is missing, else the
    /// requirement's refusal. Call it outside an audited unit of work.
    /// </summary>
    ValueTask<IActor> RequireAsync(AuthorizationRequirement requirement, CancellationToken cancellationToken = default);

    /// <summary>
    /// The same check for use inside an audited unit of work: null when the requirement is met, otherwise the denial, which has
    /// <b>not</b> been recorded. The caller refuses the unit with it, and the unit records it once it has rolled back.
    /// </summary>
    ValueTask<AuthorizationDenial?> FindDenialAsync(AuthorizationRequirement requirement, CancellationToken cancellationToken = default);

    /// <summary>
    /// The denial of a requirement the caller itself found unmet, from authority it read under lock. Not recorded here, as with
    /// <see cref="FindDenialAsync"/>.
    /// </summary>
    AuthorizationDenial Deny(AuthorizationRequirement requirement, AuthorizationReason reason);
}
