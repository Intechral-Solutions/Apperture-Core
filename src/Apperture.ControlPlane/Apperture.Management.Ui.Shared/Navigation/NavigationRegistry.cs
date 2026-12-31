using Apperture.Management.Ui.Shared.Models;

namespace Apperture.Management.Ui.Shared.Navigation;

/// <summary>
/// The one list of pages. Menus, the active area, static page titles and item links are all read from it.
/// A test fails when a page address is missing here.
/// </summary>
public static partial class NavigationRegistry
{
    // Lazy because the page list is initialized in the other half of this partial class, and C# does not define the
    // order between files.
    private static readonly Lazy<IReadOnlyDictionary<string, NavigationPage>> ByKey =
        new(() => Pages.ToDictionary(p => p.Key, StringComparer.Ordinal));

    private static readonly Lazy<IReadOnlyList<(NavigationPage Page, string[] Template)>> Templates =
        new(() => Pages.Select(p => (p, Split(p.RoutePattern))).ToList());

    /// <summary>The page with this key, or null.</summary>
    public static NavigationPage? Find(string? key) =>
        key is not null && ByKey.Value.TryGetValue(key, out var page) ? page : null;

    /// <summary>The menu heading with this key, or null.</summary>
    public static NavigationGroup? FindGroup(string? key) =>
        key is null ? null : Groups.FirstOrDefault(g => g.Key == key);

    /// <summary>
    /// The page that serves <paramref name="path"/>, or null. As in the router, a literal segment beats a parameter.
    /// </summary>
    public static NavigationPage? Match(string path) => Match(Split(EntityShellTitles.NormalizePath(path)));

    /// <summary>
    /// The page that serves <paramref name="path"/>, or the nearest registered page above it. The home page is not
    /// above anything, so an unknown address has no owner.
    /// </summary>
    public static NavigationPage? MatchNearest(string path)
    {
        var segments = Split(EntityShellTitles.NormalizePath(path));
        if (segments.Length == 0)
            return Match(segments);

        for (var length = segments.Length; length > 0; length--)
        {
            if (Match(segments[..length]) is { } page)
                return page;
        }

        return null;
    }

    /// <summary>Builds every area's menu, unfiltered. The server removes what the person may not use.</summary>
    public static Dictionary<string, DomainMenu> BuildMenus()
    {
        var entries = Pages
            .Where(p => p.Menu is not null)
            .Select(p => new Entry(p.Key, p.Domain!, p.Menu!.Label ?? p.Title, p.RoutePattern, p.Menu))
            .Concat(Groups.Select(g => new Entry(g.Key, g.Domain, g.Label, Find(g.LandingPage)!.RoutePattern, g.Menu)))
            .ToList();

        // Insertion order is rail order.
        var menus = new Dictionary<string, DomainMenu>(StringComparer.OrdinalIgnoreCase);
        foreach (var domain in Domains)
        {
            menus[domain] = new DomainMenu
            {
                Title = null,
                Items = Children(entries.Where(e => e.Domain == domain).ToList(), parent: null) ?? [],
            };
        }

        return menus;
    }

    private static List<DomainMenuItem>? Children(IReadOnlyList<Entry> entries, string? parent)
    {
        var items = entries
            .Where(e => e.Menu.Parent == parent)
            .OrderBy(e => e.Menu.Order)
            .Select(e => new DomainMenuItem
            {
                Id = e.Menu.Id,
                Text = e.Label,
                Href = e.Href,
                RequiredCapability = e.Menu.Capability == MenuPlacement.SignedInOnly ? null : e.Menu.Capability,
                Children = Children(entries, e.Key),
            })
            .ToList();

        return items.Count == 0 ? null : items;
    }

    private static NavigationPage? Match(string[] segments)
    {
        NavigationPage? best = null;
        string[]? bestTemplate = null;
        foreach (var (page, template) in Templates.Value)
        {
            if (Fits(segments, template) && (bestTemplate is null || IsMoreSpecific(template, bestTemplate)))
            {
                best = page;
                bestTemplate = template;
            }
        }

        return best;
    }

    private static bool Fits(string[] segments, string[] template)
    {
        for (var i = 0; i < template.Length; i++)
        {
            if (IsCatchAll(template[i]))
                return true;
            if (i >= segments.Length)
                return i == template.Length - 1 && template[i].EndsWith("?}", StringComparison.Ordinal);
            if (!IsParameter(template[i]) && !string.Equals(segments[i], template[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return segments.Length == template.Length;
    }

    /// <summary>Compares two templates that fit the same path. The first difference decides.</summary>
    private static bool IsMoreSpecific(string[] candidate, string[] current)
    {
        for (var i = 0; i < Math.Min(candidate.Length, current.Length); i++)
        {
            var difference = Weight(candidate[i]) - Weight(current[i]);
            if (difference != 0)
                return difference > 0;
        }

        // Only an optional or catch-all tail can make the lengths differ. The shorter template is the exact one.
        return candidate.Length < current.Length;
    }

    private static int Weight(string segment) => IsCatchAll(segment) ? 0 : IsParameter(segment) ? 1 : 2;

    internal static bool IsParameter(string segment) => segment.StartsWith('{');

    private static bool IsCatchAll(string segment) => segment.StartsWith("{*", StringComparison.Ordinal);

    internal static string[] Split(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The name in a parameter segment, without the marks for an optional or a remaining part.</summary>
    internal static string ParameterName(string segment) => segment.Trim('{', '}', '*', '?');

    internal static IEnumerable<string> ParameterNames(string pattern) => Split(pattern).Where(IsParameter).Select(ParameterName);

    /// <summary>The pattern with each parameter replaced by its escaped value. A missing optional value is left out.</summary>
    internal static string FillParameters(string pattern, Func<string, string?> valueOf)
    {
        var segments = Split(pattern).Select(s => IsParameter(s) ? Uri.EscapeDataString(valueOf(ParameterName(s)) ?? "") : s);
        return "/" + string.Join('/', segments.Where(s => s.Length > 0));
    }

    private sealed record Entry(string Key, string Domain, string Label, string Href, MenuPlacement Menu);
}
