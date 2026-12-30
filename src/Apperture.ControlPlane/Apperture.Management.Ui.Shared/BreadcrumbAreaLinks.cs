using Apperture.Management.Ui.Shared.Models;

namespace Apperture.Management.Ui.Shared;

/// <summary>
/// A trail starts with its area, and that link leads to the area's main page. Someone may be allowed to open Runs but
/// not that main page, so the link then leads to the first page their menu holds for the area.
/// </summary>
public static class BreadcrumbAreaLinks
{
    /// <param name="parents">The trail without the current page.</param>
    /// <param name="getDomain">The menus the server returned for this person.</param>
    public static IReadOnlyList<BreadcrumbItem> Apply(
        IReadOnlyList<BreadcrumbItem> parents,
        Func<string, DomainMenu?> getDomain)
    {
        if (parents.Count == 0 || !SectionOwnerConstants.KnownRailDomains.Contains(parents[0].Label))
            return parents;

        var area = parents[0];
        var entries = getDomain(area.Label)?.Items ?? [];
        if (entries.Any(e => string.Equals(e.Href, area.Href, StringComparison.OrdinalIgnoreCase)))
            return parents;

        // No entry at all leaves plain text, never a link that will be refused.
        var first = entries.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.Href))?.Href;
        return [area with { Href = first }, .. parents.Skip(1)];
    }
}
