using System.Diagnostics.CodeAnalysis;
using Apperture.Core.Domain.Navigation;

namespace Apperture.Management.Ui.Shared.Navigation;

/// <summary>One item whose name a trail shows: its main page and its id.</summary>
/// <param name="PageKey">Key of the item's main page.</param>
/// <param name="Id">The item's id. <see cref="ItemLink.NestedId"/> of the two when the address holds two values.</param>
public sealed record TrailSubject(string PageKey, string Id);

/// <summary>A page with the values its address holds: the page someone is on, came from or is going to.</summary>
public sealed class NavigationPlace
{
    private readonly IReadOnlyDictionary<string, string> _values;

    private NavigationPlace(NavigationPage page, IReadOnlyDictionary<string, string> values)
    {
        Page = page;
        _values = values;
        Chain = BuildChain(page);
        Item = Chain.FirstOrDefault(p => p.HasParameters);
        IsAction = page.IsAction || (page.HasOptionalParameter && Id is null or "new");
    }

    /// <summary>The page. An address kept for old links gives the page that replaced it.</summary>
    public NavigationPage Page { get; }

    /// <summary>The pages that contain this one, outermost first, ending with this one.</summary>
    public IReadOnlyList<NavigationPage> Chain { get; }

    /// <summary>
    /// The outermost page in <see cref="Chain"/> that is about one item. Everything below it is inside that item.
    /// Null for a page that is not about one item, such as a list.
    /// </summary>
    public NavigationPage? Item { get; }

    /// <summary>True for a form or a launch page. It belongs to the page that opened it and is never a context.</summary>
    public bool IsAction { get; }

    /// <summary>The id in this page's address, or null when the page is not about one item.</summary>
    public string? Id => IdOf(Page);

    /// <summary>
    /// The page that serves <paramref name="path"/>. Null for an unknown address and for a page that no trail leads to
    /// or from.
    /// </summary>
    public static NavigationPlace? Find(string path)
    {
        path = EntityShellTitles.NormalizePath(path);
        if (NavigationRegistry.Match(path) is not { HasTrail: true } page)
            return null;

        var values = ReadValues(page.RoutePattern, path);
        return new NavigationPlace(NavigationRegistry.Find(page.AliasOf) ?? page, values);
    }

    /// <summary>
    /// <paramref name="page"/> for the item with this id, or null when there is no such address. An id can equal a
    /// literal sibling address, such as "new". The router would open that page instead.
    /// </summary>
    public static NavigationPlace? Find(NavigationPage page, string? id) =>
        TryBuildAddress(page, id, out var address) && NavigationRegistry.Match(address) == page ? Find(address) : null;

    /// <summary>The page's address without a query.</summary>
    public string Address => AddressOf(Page);

    /// <summary>The address of a page in <see cref="Chain"/>.</summary>
    public string AddressOf(NavigationPage page) =>
        NavigationRegistry.FillParameters(page.RoutePattern, name => _values.GetValueOrDefault(name));

    /// <summary>
    /// The item that <paramref name="page"/> is the main page of, or null for a list or for a page about part of an
    /// item.
    /// </summary>
    public TrailSubject? SubjectOf(NavigationPage page)
    {
        var above = NavigationRegistry.Find(page.BreadcrumbParent);
        return page.ParameterCount > (above?.ParameterCount ?? 0) && IdOf(page) is { } id
            ? new TrailSubject(page.Key, id)
            : null;
    }

    /// <summary>True when both are the same item, whichever of its pages they are, or the same list.</summary>
    public bool IsSameItemAs(NavigationPlace other) =>
        Item is null || other.Item is null
            ? Item == other.Item && Page == other.Page
            : Item == other.Item && IdOf(Item) == other.IdOf(other.Item);

    /// <summary>True when this page sits below <paramref name="list"/>, which is not about one item.</summary>
    public bool IsInside(NavigationPlace list) => list.Item is null && list.Page != Page && Chain.Contains(list.Page);

    /// <summary>The id in the address of a page in <see cref="Chain"/>.</summary>
    internal string? IdOf(NavigationPage page)
    {
        var values = NavigationRegistry.ParameterNames(page.RoutePattern).Select(n => _values.GetValueOrDefault(n)).ToList();
        return values.Count == 0 || values.Any(string.IsNullOrEmpty)
            ? null
            : values.Aggregate((outer, inner) => ItemLink.NestedId(outer!, inner!));
    }

    private static List<NavigationPage> BuildChain(NavigationPage page)
    {
        var chain = new List<NavigationPage>();
        for (var next = page; next is not null; next = NavigationRegistry.Find(next.BreadcrumbParent))
            chain.Insert(0, next);
        return chain;
    }

    private static bool TryBuildAddress(NavigationPage page, string? id, [NotNullWhen(true)] out string? address)
    {
        address = null;
        var names = NavigationRegistry.ParameterNames(page.RoutePattern).ToList();
        if (names.Count == 0)
        {
            address = id is null ? page.RoutePattern : null;
            return address is not null;
        }

        if (!ItemLink.IsSafeId(id))
            return false;

        string[] values = [id];
        if (names.Count == 2)
        {
            if (!ItemLink.TrySplitNestedId(id, out var outer, out var inner))
                return false;
            values = [outer, inner];
        }

        if (names.Count != values.Length)
            return false;

        address = NavigationRegistry.FillParameters(page.RoutePattern, name => values[names.IndexOf(name)]);
        return true;
    }

    private static Dictionary<string, string> ReadValues(string pattern, string path)
    {
        var template = NavigationRegistry.Split(pattern);
        var segments = NavigationRegistry.Split(path);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < template.Length && i < segments.Length; i++)
        {
            if (NavigationRegistry.IsParameter(template[i]))
                values[NavigationRegistry.ParameterName(template[i])] = Uri.UnescapeDataString(segments[i]);
        }

        return values;
    }
}
