using System.Diagnostics.CodeAnalysis;
using Apperture.Core.Domain.Navigation;
using Microsoft.Extensions.Configuration;

namespace Apperture.ControlPlane.Security;

/// <summary>
/// Links for notification emails. They use the management UI's own address, <c>ShellUi:ManagementUiUrl</c>. Without
/// it there is no link, because a guessed address would lead the reader somewhere else.
/// </summary>
public sealed class NotificationLinkBuilder
{
    private readonly IConfiguration _configuration;

    public NotificationLinkBuilder(IConfiguration configuration) => _configuration = configuration;

    /// <summary>The address of the management UI without a trailing slash, or null when none is configured.</summary>
    public string? UiAddress =>
        IsWebAddress(_configuration["ShellUi:ManagementUiUrl"]?.Trim(), out var address) ? address.TrimEnd('/') : null;

    /// <summary>The permanent address of the item, or null when there is no item or no configured address.</summary>
    public string? Open(ItemLink? target) =>
        target is not null && UiAddress is { } address ? address + ItemOpenPath.For(target) : null;

    private static bool IsWebAddress(string? value, [NotNullWhen(true)] out string? address)
    {
        address = value;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}
