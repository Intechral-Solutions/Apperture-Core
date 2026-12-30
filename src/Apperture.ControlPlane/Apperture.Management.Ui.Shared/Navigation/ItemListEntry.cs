using Apperture.Management.Ui.Shared.Models;

namespace Apperture.Management.Ui.Shared.Navigation;

/// <summary>Finds the list an item belongs to, for someone whose item cannot be shown.</summary>
public static class ItemListEntry
{
    /// <summary>
    /// The menu entry of the list above <paramref name="path"/>, or null when the person's own menu leaves it out. A
    /// list they may not open is never offered.
    /// </summary>
    /// <param name="path">The address of the item's page.</param>
    /// <param name="getDomain">The menus the server returned for this person.</param>
    public static DomainMenuItem? Find(string path, Func<string, DomainMenu?> getDomain)
    {
        var page = NavigationRegistry.Find(NavigationRegistry.Match(path)?.BreadcrumbParent);

        // A page about part of an item, such as an integration's runs, sits under the item's own page first.
        while (page is { Menu: null })
            page = NavigationRegistry.Find(page.BreadcrumbParent);

        return page?.Domain is { } domain ? FindEntry(getDomain(domain)?.Items, page.RoutePattern) : null;
    }

    private static DomainMenuItem? FindEntry(IReadOnlyList<DomainMenuItem>? items, string href)
    {
        foreach (var item in items ?? [])
        {
            if (string.Equals(item.Href, href, StringComparison.OrdinalIgnoreCase))
                return item;
            if (FindEntry(item.Children, href) is { } child)
                return child;
        }

        return null;
    }
}
