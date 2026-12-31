using System.Diagnostics.CodeAnalysis;
using Apperture.Core.Domain.Navigation;

namespace Apperture.Management.Ui.Shared.Navigation;

/// <summary>
/// Turns typed links into page addresses. This is the only place that does so. A link that names nothing known
/// resolves to nothing, and is then shown as plain text.
/// </summary>
public static class NavigationLinks
{
    /// <summary>
    /// The address of the item's page. A view this item does not have opens its main page.
    /// </summary>
    public static bool TryResolve(ItemLink? link, [NotNullWhen(true)] out string? href)
    {
        href = null;

        // Links also arrive as plain JSON, which does not pass through ItemLink.TryCreate.
        if (link is null || !ItemTypes.IsKnown(link.Type) || !ItemLink.IsSafeId(link.Id))
            return false;

        var page = FindItemPage(link.Type, link.View) ?? FindItemPage(link.Type, view: null);
        if (page is null)
            return false;

        href = NavigationPlace.Find(page, link.Id)?.Address;
        return href is not null;
    }

    /// <summary>The page's address with the filters it declares. Other filters are dropped.</summary>
    public static bool TryResolve(PageLink? link, [NotNullWhen(true)] out string? href)
    {
        href = null;
        if (NavigationRegistry.Find(link?.PageKey) is not { } page || page.RoutePattern.Contains('{'))
            return false;

        var query = (link!.Filters ?? [])
            .Where(f => f is not null
                && page.LinkFilters.Contains(f.Name, StringComparer.Ordinal)
                && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => $"{f.Name}={Uri.EscapeDataString(f.Value)}")
            .ToList();

        href = query.Count == 0 ? page.RoutePattern : $"{page.RoutePattern}?{string.Join('&', query)}";
        return true;
    }

    /// <summary>The address of the item or the page, whichever the target names.</summary>
    public static bool TryResolve(LinkTarget? target, [NotNullWhen(true)] out string? href) =>
        target?.Item is { } item ? TryResolve(item, out href) : TryResolve(target?.Page, out href);

    private static NavigationPage? FindItemPage(string type, string? view) =>
        NavigationRegistry.Pages.FirstOrDefault(p =>
            p.ItemType == type && p.ItemView == view && p.AliasOf is null);
}
