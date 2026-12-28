using Apperture.Core.Application.Audit;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Governance;
using Apperture.Shared.Kernel;
using AuditEvent = Apperture.Core.Application.Audit.AuditEvent;

namespace Apperture.ControlPlane.Security;

/// <inheritdoc />
public sealed class AuthorizationEnforcer : IAuthorizationEnforcer
{
    private readonly IPrincipalContext _principalContext;
    private readonly IAuthorizationService _authorization;
    private readonly IResourceDescriptorRegistry _registry;
    private readonly IAuditEventWriter _events;

    public AuthorizationEnforcer(
        IPrincipalContext principalContext,
        IAuthorizationService authorization,
        IResourceDescriptorRegistry registry,
        IAuditEventWriter events)
    {
        _principalContext = principalContext;
        _authorization = authorization;
        _registry = registry;
        _events = events;
    }

    /// <inheritdoc />
    public async ValueTask<IActor> RequireAsync(AuthorizationRequirement requirement, CancellationToken cancellationToken = default)
    {
        var (actor, decision) = await DecideAsync(requirement, cancellationToken).ConfigureAwait(false);
        if (actor is not null && decision.IsAllowed)
            return actor;

        var denial = DenialOf(requirement, decision);
        if (denial.Event is not null)
            await RecordAsync(denial.Event, decision.Reason).ConfigureAwait(false);
        throw denial.Exception;
    }

    /// <inheritdoc />
    public async ValueTask<AuthorizationDenial?> FindDenialAsync(AuthorizationRequirement requirement, CancellationToken cancellationToken = default)
    {
        var (actor, decision) = await DecideAsync(requirement, cancellationToken).ConfigureAwait(false);
        return actor is not null && decision.IsAllowed ? null : DenialOf(requirement, decision);
    }

    /// <inheritdoc />
    public AuthorizationDenial Deny(AuthorizationRequirement requirement, AuthorizationReason reason) =>
        DenialOf(requirement, AuthorizationDecision.Deny(requirement.Permission, reason));

    private async ValueTask<(IActor? Actor, AuthorizationDecision Decision)> DecideAsync(AuthorizationRequirement requirement, CancellationToken cancellationToken)
    {
        var actor = await _principalContext.GetCurrentActorAsync(cancellationToken).ConfigureAwait(false);
        if (actor is null)
            return (null, AuthorizationDecision.Deny(requirement.Permission, AuthorizationReason.NotAuthenticated));

        var decision = await _authorization
            .DecideAsync(actor, requirement.Permission, requirement.Resource, requirement.ResourceIdentity, cancellationToken)
            .ConfigureAwait(false);
        return (actor, decision);
    }

    private AuthorizationDenial DenialOf(AuthorizationRequirement requirement, AuthorizationDecision decision)
    {
        // A permission the catalog does not define is recorded without a sensitivity rather than passed over in silence.
        var defined = PermissionDefinitionLookup.Find(_registry, requirement.Permission);
        var denied = defined?.Sensitivity == PermissionSensitivity.Standard
            ? null
            : AuditEvents.AuthorizationDenied(defined?.Identity ?? requirement.Permission, defined?.Sensitivity, decision.Reason);

        Exception exception = decision switch
        {
            { Outcome: AuthorizationOutcome.StepUpRequired } => StrongAuthenticationException.For(decision.StepUpCode!),
            { Reason: AuthorizationReason.NotAuthenticated } => new UnauthorizedAccessException("No authenticated actor."),
            _ => requirement.Refusal?.Invoke() ?? new UnauthorizedAccessException(requirement.RefusalMessage),
        };
        return new AuthorizationDenial(denied, exception);
    }

    /// <summary>
    /// Writes the row on its own transaction, even when the request has been cancelled. A failure to write is logged by the
    /// writer and does not change the refusal.
    /// </summary>
    private async ValueTask RecordAsync(AuditEvent denied, AuthorizationReason reason)
    {
        var actor = reason == AuthorizationReason.NotAuthenticated ? AuditActor.Anonymous : AuditActor.CurrentPrincipal;
        await _events.TryWriteAsync(denied, actor, CancellationToken.None).ConfigureAwait(false);
    }
}
