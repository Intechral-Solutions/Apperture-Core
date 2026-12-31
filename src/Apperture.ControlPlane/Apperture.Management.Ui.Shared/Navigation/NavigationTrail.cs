using Apperture.Core.Domain.Navigation;

namespace Apperture.Management.Ui.Shared.Navigation;

/// <summary>
/// The places someone passed through to reach a page, kept in the page's address. The address holds known item types,
/// page keys and ids only, never a name or another address. A trail grants nothing: each page checks permission.
/// </summary>
public static class NavigationTrail
{
    /// <summary>The query parameter that holds the trail.</summary>
    public const string QueryParameter = "trail";

    /// <summary>Contexts a trail shows, the current page included. The oldest is dropped first.</summary>
    public const int MaxContexts = 5;

    private const string PagePrefix = "page~";

    // An id never leaves an unescaped '~', so two in a row occur only between entries.
    private const string Separator = "~~";

    // Every link on a page asks about the same address. The pair is replaced as a whole, so a race only repeats work.
    private static Tuple<string, Position?>? _last;

    /// <summary>
    /// The address to use for a link to <paramref name="href"/> on the page at <paramref name="currentUri"/>. It
    /// carries the trail, or no trail when the link starts afresh. An address outside the page list is not changed.
    /// </summary>
    public static string Follow(string currentUri, string href)
    {
        if (string.IsNullOrWhiteSpace(href) || !href.StartsWith('/') || href.StartsWith("//", StringComparison.Ordinal))
            return href;

        var address = SplitAddress(href);
        if (NavigationPlace.Find(address.Path) is not { } target)
            return href;

        var stops = PositionAt(currentUri) is { } position ? Next(position, target, hasQuery: address.Query.Length > 0) : [];
        return Join(address, stops);
    }

    /// <summary>
    /// The places in the address, oldest first. An entry that is unknown, damaged or already in the trail is left
    /// out.
    /// </summary>
    public static IReadOnlyList<NavigationPlace> Read(string uri) => PositionAt(uri)?.Stops ?? [];

    /// <summary><paramref name="address"/> with a trail of <paramref name="stops"/>.</summary>
    public static string WithStops(string address, IReadOnlyList<NavigationPlace> stops) =>
        Join(SplitAddress(address), stops);

    private static IReadOnlyList<NavigationPlace> Next(Position from, NavigationPlace target, bool hasQuery)
    {
        // Tabs, filters and sorting stay in the same place.
        if (target.IsSameItemAs(from.Place))
            return from.Stops;

        // Going back to a place in the trail returns to that point.
        for (var i = 0; i < from.Stops.Count; i++)
        {
            if (from.Stops[i].IsSameItemAs(target))
                return from.Stops.Take(i).ToList();
        }

        // Up to the list itself, not to a filtered view of it.
        if (from.Place.IsInside(target) && !hasQuery)
            return [];

        if (from.Place.IsAction)
            return AddOwner(from);

        // Down from a list. The structure already shows the list, unless the list itself was opened from elsewhere.
        if (target.IsInside(from.Place))
            return from.Stops.Count == 0 ? [] : Add(from.Stops, from.Place);

        return from.Place.Item is not null || (target.Item is not null && !target.IsAction)
            ? Add(from.Stops, from.Place)
            : [];
    }

    // An action is not a context. What it leads to was opened from the item it belongs to.
    private static IReadOnlyList<NavigationPlace> AddOwner(Position from)
    {
        var owner = from.Place.Chain.LastOrDefault(p => p.HasParameters && !p.IsAction);
        return owner is not null && NavigationPlace.Find(from.Place.AddressOf(owner)) is { IsAction: false } place
            ? Add(from.Stops, place)
            : from.Stops;
    }

    private static IReadOnlyList<NavigationPlace> Add(IReadOnlyList<NavigationPlace> stops, NavigationPlace place)
    {
        // An id the address may not hold cannot be returned to, so the trail goes on without it.
        if (Encode(place) is null)
            return stops;

        return stops.Append(place).TakeLast(MaxContexts - 1).ToList();
    }

    private static Position? PositionAt(string uri)
    {
        var last = _last;
        if (last?.Item1 == uri)
            return last.Item2;

        var address = SplitAddress(ToLocal(uri));
        var place = NavigationPlace.Find(address.Path);
        var position = place is null ? null : new Position(place, ReadStops(address.Trail, place));
        _last = Tuple.Create(uri, position);
        return position;
    }

    private static List<NavigationPlace> ReadStops(string? trail, NavigationPlace current)
    {
        var stops = new List<NavigationPlace>();
        foreach (var entry in (trail ?? "").Split(Separator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (Decode(entry) is not { } stop)
                continue;
            if (stop.IsSameItemAs(current))
                break;
            if (!stops.Any(s => s.IsSameItemAs(stop)))
                stops.Add(stop);
        }

        return stops.TakeLast(MaxContexts - 1).ToList();
    }

    private static string? Encode(NavigationPlace place)
    {
        var id = place.Id;
        if (NavigationPlace.Find(place.Page, id) is null)
            return null;

        if (place.Page.ItemType is { } type)
            return new ItemLink(type, id!, place.Page.ItemView).ToCompact();

        var key = Escape(place.Page.Key);
        return id is null ? PagePrefix + key : $"{PagePrefix}{key}~{Escape(id)}";
    }

    private static NavigationPlace? Decode(string entry)
    {
        if (!entry.StartsWith(PagePrefix, StringComparison.Ordinal))
        {
            return ItemLink.TryParse(entry, out var link) && NavigationLinks.TryResolve(link, out var address)
                ? NavigationPlace.Find(address)
                : null;
        }

        var parts = entry[PagePrefix.Length..].Split('~');
        if (parts.Length > 2 || NavigationRegistry.Find(Uri.UnescapeDataString(parts[0])) is not { ItemType: null, AliasOf: null } page)
            return null;

        var place = NavigationPlace.Find(page, parts.Length == 2 ? Uri.UnescapeDataString(parts[1]) : null);
        return place is { IsAction: false } ? place : null;
    }

    private static string Escape(string value) => Uri.EscapeDataString(value).Replace("~", "%7E", StringComparison.Ordinal);

    private static string ToLocal(string uri) =>
        AppNavigationUri.TryGetHttpAbsolute(uri.Trim(), out var absolute) ? absolute.PathAndQuery : uri.Trim();

    private static Address SplitAddress(string href)
    {
        var hash = href.IndexOf('#', StringComparison.Ordinal);
        var fragment = hash < 0 ? "" : href[hash..];
        var rest = hash < 0 ? href : href[..hash];
        var mark = rest.IndexOf('?', StringComparison.Ordinal);
        var path = mark < 0 ? rest : rest[..mark];

        string? trail = null;
        var query = new List<string>();
        foreach (var part in mark < 0 ? [] : rest[(mark + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith(QueryParameter + "=", StringComparison.OrdinalIgnoreCase))
                trail ??= Uri.UnescapeDataString(part[(QueryParameter.Length + 1)..]);
            else
                query.Add(part);
        }

        return new Address(path, string.Join('&', query), trail, fragment);
    }

    private static string Join(Address address, IReadOnlyList<NavigationPlace> stops)
    {
        var entries = stops.Select(Encode).OfType<string>().ToList();
        var query = entries.Count == 0
            ? address.Query
            : string.Join('&', new[] { address.Query, $"{QueryParameter}={Uri.EscapeDataString(string.Join(Separator, entries))}" }
                .Where(p => p.Length > 0));
        return address.Path + (query.Length == 0 ? "" : "?" + query) + address.Fragment;
    }

    private sealed record Position(NavigationPlace Place, IReadOnlyList<NavigationPlace> Stops);

    private sealed record Address(string Path, string Query, string? Trail, string Fragment);
}
