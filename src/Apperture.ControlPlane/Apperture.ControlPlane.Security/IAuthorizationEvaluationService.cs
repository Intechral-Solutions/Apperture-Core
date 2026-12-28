using Apperture.Core.Domain.Governance;

namespace Apperture.ControlPlane.Security;

/// <summary>
/// Shared authorization evaluation seam for consistent behavior across layers.
/// </summary>
public interface IAuthorizationEvaluationService
{
    /// <summary>True exactly when <see cref="DecideAsync"/> answers <see cref="AuthorizationOutcome.Allowed"/>. Records nothing.</summary>
    ValueTask<bool> EvaluateAsync(AuthorizationEvaluationContext context, CancellationToken cancellationToken = default);

    /// <summary>
    /// The decision with its reason. Records nothing: asking whether something is allowed is not an attempt to do it. A service
    /// that refuses a request because of the answer uses <see cref="IAuthorizationEnforcer"/>, which does record it.
    /// </summary>
    async ValueTask<AuthorizationDecision> DecideAsync(AuthorizationEvaluationContext context, CancellationToken cancellationToken = default) =>
        await EvaluateAsync(context, cancellationToken).ConfigureAwait(false)
            ? AuthorizationDecision.Allow(context.Permission)
            : AuthorizationDecision.Deny(context.Permission, AuthorizationReason.NotGranted);
}

