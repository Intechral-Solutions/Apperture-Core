using Apperture.ControlPlane.Security;
using Microsoft.Extensions.Configuration;

namespace Apperture.UnitTests.Notifications;

internal static class NotificationLinks
{
    /// <summary>
    /// The link builder with this UI address. The host address, which emails once used, is always set to something else.
    /// </summary>
    public static NotificationLinkBuilder WithUiAddress(string? address) =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ShellUi:ManagementUiUrl"] = address,
                ["ShellUi:ManagementHostUrl"] = "https://host.example.com",
            })
            .Build());
}
