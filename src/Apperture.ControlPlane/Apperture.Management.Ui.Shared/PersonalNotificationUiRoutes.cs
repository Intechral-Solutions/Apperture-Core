namespace Apperture.Management.Ui.Shared;

using Apperture.Management.Client;
using Apperture.Management.Ui.Shared.Navigation;

public static class PersonalNotificationUiRoutes
{
    public static string Inbox() => "/me/notifications";

    public static string AdminInstanceDetail(string instanceId) =>
        NotificationUiRoutes.InstanceDetail(instanceId);

    /// <summary>The item the notification is about, else the notification's own page when permitted, else null.</summary>
    public static string? ResolveOpenTarget(PersonalNotificationInboxItemDto item, bool canOpenAdminInstanceDetail)
    {
        if (NavigationLinks.TryResolve(item.Target, out var target))
            return target;

        if (canOpenAdminInstanceDetail && item.CanOpenAdminInstanceDetail)
            return AdminInstanceDetail(item.NotificationInstanceId);

        return null;
    }
}
