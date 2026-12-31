namespace Apperture.Management.Ui.Shared.Navigation;

/// <summary>Where a page or group sits in its area's menu.</summary>
/// <param name="Order">Position among its siblings.</param>
/// <param name="Capability">
/// A <see cref="DomainMenuCapabilityTokens"/> value, or <see cref="SignedInOnly"/>. Always stated, so an entry can
/// never be shown to everyone by omission. It hides the entry only; the page and API authorize on their own.
/// </param>
/// <param name="Parent">Key of the page or group it sits under. Null places it at the top of the menu.</param>
/// <param name="Label">Menu text when it differs from the page title.</param>
/// <param name="Id">Stable id for the entry's expanded state, when it needs one.</param>
public sealed record MenuPlacement(
    int Order,
    string Capability,
    string? Parent = null,
    string? Label = null,
    string? Id = null)
{
    /// <summary>Every signed-in person sees the entry.</summary>
    public const string SignedInOnly = "SignedInOnly";
}

/// <summary>
/// One page address and everything navigation needs to know about it. The three parents are independent and are
/// never derived from each other: <see cref="Domain"/> (which area is active), <see cref="MenuPlacement.Parent"/>
/// (where it sits in the menu) and <see cref="BreadcrumbParent"/> (which page contains it).
/// </summary>
/// <param name="Key">Stable name, unique in the registry.</param>
/// <param name="RoutePattern">The page's route template, exactly as the page declares it.</param>
/// <param name="Title">The page's static title. A page about one item shows the item's name once it has loaded.</param>
/// <param name="Icon">The page's icon.</param>
public sealed record NavigationPage(string Key, string RoutePattern, string Title, NavIcon Icon)
{
    /// <summary>Owning area. Null for pages outside every area, such as the person's own account.</summary>
    public string? Domain { get; init; }

    /// <summary>Key of the page that contains this one. Null at the top.</summary>
    public string? BreadcrumbParent { get; init; }

    /// <summary>
    /// Key of a menu heading the trail shows between this page and <see cref="BreadcrumbParent"/>. It is not a page of
    /// its own, so it cannot be the parent.
    /// </summary>
    public string? BreadcrumbHeading { get; init; }

    /// <summary>True for the area's own page. Above other pages the trail calls it by the area's name.</summary>
    public bool IsAreaHome { get; init; }

    /// <summary>
    /// True for a form or a launch page. It sits under the page that opened it, and what it creates was opened from
    /// that page.
    /// </summary>
    public bool IsAction { get; init; }

    /// <summary>False for a page that shows no trail: it only redirects, or it comes before sign-in.</summary>
    public bool HasTrail { get; init; } = true;

    /// <summary>The page's menu entry. Null when the page is reached from other pages only.</summary>
    public MenuPlacement? Menu { get; init; }

    /// <summary>
    /// Position in the area's ordered list of landing pages. The first one the person may open is where the area
    /// leads. Null when the page is never a landing page.
    /// </summary>
    public int? DomainDefaultOrder { get; init; }

    /// <summary>The kind of item the page shows. See <see cref="Core.Domain.Navigation.ItemTypes"/>.</summary>
    public string? ItemType { get; init; }

    /// <summary>The view of the item this page shows. Null for the item's main page.</summary>
    public string? ItemView { get; init; }

    /// <summary>Key of the page that replaced this address. Set on addresses kept for old links.</summary>
    public string? AliasOf { get; init; }

    /// <summary>
    /// True when the trail labels this page with the record key in its address until the record loads, instead of
    /// <see cref="Title"/>.
    /// </summary>
    public bool TitledByRouteKey { get; init; }

    /// <summary>Query parameters a page link may set on this page.</summary>
    public IReadOnlyList<string> LinkFilters { get; init; } = [];

    /// <summary>How many values the address holds.</summary>
    internal int ParameterCount { get; } = RoutePattern.Count(c => c == '{');

    internal bool HasParameters => ParameterCount > 0;

    /// <summary>True when the address also works without its last value.</summary>
    internal bool HasOptionalParameter { get; } = RoutePattern.EndsWith("?}", StringComparison.Ordinal);
}

/// <summary>A menu heading that groups entries and leads to one of its pages.</summary>
/// <param name="Key">Stable name, unique across pages and groups.</param>
/// <param name="Label">Menu text.</param>
/// <param name="Icon">The heading's icon.</param>
/// <param name="Domain">Owning area.</param>
/// <param name="LandingPage">Key of the page the heading opens.</param>
/// <param name="Menu">Where the heading sits.</param>
public sealed record NavigationGroup(
    string Key,
    string Label,
    NavIcon Icon,
    string Domain,
    string LandingPage,
    MenuPlacement Menu);
