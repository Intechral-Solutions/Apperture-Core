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

        // An id can equal a literal sibling address, such as "new". The router would open that page instead.
        var address = FillParameter(page.RoutePattern, link.Id);
        if (NavigationRegistry.Match(address) != page)
            return false;

        href = address;
        return true;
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

    private static NavigationPage? FindItemPage(string type, string? view) =>
        NavigationRegistry.Pages.FirstOrDefault(p =>
            p.ItemType == type && p.ItemView == view && p.AliasOf is null);

    private static string FillParameter(string pattern, string id)
    {
        var start = pattern.IndexOf('{', StringComparison.Ordinal);
        var end = pattern.IndexOf('}', StringComparison.Ordinal);
        return pattern[..start] + Uri.EscapeDataString(id) + pattern[(end + 1)..];
    }
}
