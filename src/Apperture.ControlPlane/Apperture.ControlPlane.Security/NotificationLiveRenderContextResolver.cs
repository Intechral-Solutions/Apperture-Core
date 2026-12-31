using Apperture.Core.Application.Notifications;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Integration;

namespace Apperture.ControlPlane.Security;

public sealed class NotificationLiveRenderContextResolver : INotificationLiveRenderContextResolver
{
    private readonly IIntegrationRepository _integrations;
    private readonly NotificationLinkBuilder _links;

    public NotificationLiveRenderContextResolver(IIntegrationRepository integrations, NotificationLinkBuilder links)
    {
        _integrations = integrations;
        _links = links;
    }

    public async ValueTask<NotificationLiveRenderHints> ResolveAsync(
        string? integrationId,
        CancellationToken cancellationToken = default)
    {
        string? displayName = null;
        if (!string.IsNullOrWhiteSpace(integrationId))
        {
            var integration = await _integrations
                .GetByIdAsync(new IntegrationId(integrationId), cancellationToken)
                .ConfigureAwait(false);
            displayName = integration?.DisplayName;
        }

        return new NotificationLiveRenderHints(displayName, _links.UiAddress ?? "");
    }
}
