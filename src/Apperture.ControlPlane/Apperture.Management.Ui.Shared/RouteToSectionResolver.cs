using Apperture.Management.Ui.Shared.Models;
using Apperture.Management.Ui.Shared.Navigation;

namespace Apperture.Management.Ui.Shared;

/// <summary>
/// Resolves the current route path to the owning section/domain.
/// Used by the shell to determine active rail state and control panel content.
/// </summary>
public static class RouteToSectionResolver
{
    /// <summary>
    /// Resolves the given path to the owning section domain name. The page list decides for platform pages. The
    /// menus are consulted only for addresses it does not own, which are pages contributed by modules.
    /// </summary>
    public static string Resolve(
        string path,
        Func<string, DomainMenu?> getDomain,
        IEnumerable<string> getAllDomainNames)
    {
        if (NavigationRegistry.MatchNearest(path)?.Domain is { } owner)
            return owner;

        var p = EntityShellTitles.NormalizePath(path);
        foreach (var domainName in getAllDomainNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            if (SectionOwnerConstants.CustomZoneOwners.Contains(domainName))
                continue;

            var menu = getDomain(domainName);
            if (menu?.Items is null) continue;

            if (DomainMenuTree.MenuContainsActiveHref(menu, p))
                return domainName;
        }

        return "";
    }
}
