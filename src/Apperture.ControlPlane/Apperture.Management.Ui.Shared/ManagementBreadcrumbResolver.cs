using Apperture.Management.Ui.Shared.Models;
using Apperture.Management.Ui.Shared.Navigation;

namespace Apperture.Management.Ui.Shared;

/// <summary>
/// Builds the trail for an address. Where a page belongs comes from the page list. How the person got there comes from
/// <see cref="NavigationTrail"/>.
/// </summary>
public static class ManagementBreadcrumbResolver
{
    /// <summary>The whole trail with the current page last. Empty for an unknown address or a sign-in page.</summary>
    public static IReadOnlyList<BreadcrumbItem> Resolve(string path) =>
        ResolveOrientation(path) switch
        {
            { Title: not null } o => [.. o.Parents, new BreadcrumbItem(o.Title, IsCurrent: true)],
            _ => [],
        };

    /// <summary>Where the page belongs, whatever led to it.</summary>
    public static ManagementShellOrientation ResolveOrientation(string path) =>
        ResolveOrientationFromNavigationUri(PathOf(path));

    /// <summary>The trail for a full address, with the places it was opened from.</summary>
    /// <param name="navigationUri">The address with its query.</param>
    /// <param name="nameOf">
    /// What is known about an item's name. Null while it is not known, and the trail then shows the item's type.
    /// </param>
    public static ManagementShellOrientation ResolveOrientationFromNavigationUri(
        string navigationUri,
        Func<TrailSubject, ItemName?>? nameOf = null)
    {
        var path = PathOf(navigationUri);
        if (NavigationPlace.Find(path) is not { } place)
            return ManagementShellOrientation.Empty;

        nameOf ??= _ => null;
        var stops = NavigationTrail.Read(navigationUri).Where(s => !IsGone(s, nameOf)).ToList();
        var crumbs = new List<BreadcrumbItem>();
        for (var i = 0; i < stops.Count; i++)
            AddContext(crumbs, stops[i], stops.Take(i).ToList(), nameOf);
        AddContext(crumbs, place, stops, nameOf);

        var current = crumbs[^1];
        return new ManagementShellOrientation(
            crumbs.Take(crumbs.Count - 1).ToList(),
            Title(place, place.Page),
            ResolveRouteSubtitle(path))
        {
            OpenedFrom = current.OpenedFrom,
            Subject = current.Subject,
        };
    }

    /// <summary>Adds the crumbs of one place. The last one is the place itself.</summary>
    /// <param name="before">The places it was opened from, oldest first.</param>
    private static void AddContext(
        List<BreadcrumbItem> crumbs,
        NavigationPlace place,
        IReadOnlyList<NavigationPlace> before,
        Func<TrailSubject, ItemName?> nameOf)
    {
        var previous = before.Count == 0 ? null : before[^1];
        var isInsidePrevious = previous is not null && place.IsInside(previous);
        IEnumerable<NavigationPage> pages;
        if (previous is null)
        {
            AddArea(crumbs, place);
            pages = place.Chain;
        }
        else if (isInsidePrevious)
        {
            pages = place.Chain.SkipWhile(p => p != previous.Page).Skip(1);
        }
        else
        {
            // The list that holds the item is left out, so the trail stays short.
            var start = place.Item ?? place.Page;
            pages = place.Chain.SkipWhile(p => p != start);
        }

        // An action sits under the page that started it.
        var opensContext = previous is not null && !isInsidePrevious
            && !(place.IsAction && (place.Item is null || place.Item == place.Page));

        var isHidden = false;
        foreach (var page in pages)
        {
            if (previous is null && NavigationRegistry.FindGroup(page.BreadcrumbHeading) is { } heading)
                crumbs.Add(new BreadcrumbItem(heading.Label, NavigationRegistry.Find(heading.LandingPage)!.RoutePattern));

            var subject = place.SubjectOf(page);
            var name = subject is null ? null : nameOf(subject);
            // What is inside an item the person may not see is hidden with it.
            isHidden |= name is { Status: ItemNameStatus.Hidden };
            crumbs.Add(new BreadcrumbItem(
                name is { Status: ItemNameStatus.Known, Text: { } text } ? text
                    : isHidden ? page.Title
                    : page.IsAreaHome && page != place.Page ? page.Domain!
                    : Title(place, page),
                isHidden ? null : NavigationTrail.WithStops(place.AddressOf(page), before))
            {
                OpenedFrom = opensContext,
                Subject = subject,
            });
            opensContext = false;
        }
    }

    /// <summary>An area without a page of its own gives its heading the address of its first page.</summary>
    private static void AddArea(List<BreadcrumbItem> crumbs, NavigationPlace place)
    {
        var root = place.Chain[0];
        if (root.Domain is null || root.Domain == root.Title || (root.IsAreaHome && root != place.Page))
            return;

        var home = NavigationRegistry.Pages.Where(p => p.Domain == root.Domain && p.DomainDefaultOrder is not null)
            .MinBy(p => p.DomainDefaultOrder);
        crumbs.Add(new BreadcrumbItem(root.Domain, home?.RoutePattern));
    }

    // A deleted item cannot be returned to.
    private static bool IsGone(NavigationPlace place, Func<TrailSubject, ItemName?> nameOf) =>
        place.Chain.Any(p => place.SubjectOf(p) is { } subject && nameOf(subject) is { Status: ItemNameStatus.Gone });

    private static string Title(NavigationPlace place, NavigationPage page) =>
        page.TitledByRouteKey && place.SubjectOf(page) is { } subject ? subject.Id : page.Title;

    private static string PathOf(string navigationUri) =>
        EntityShellTitles.NormalizePath(ManagementShellOrientationTracker.GetObservationKey(navigationUri));

    private static string? ResolveRouteSubtitle(string path)
    {
        var p = path.TrimEnd('/');
        if (p.Length == 0)
            p = "/";

        if (NavPathMatching.IsPathUnder(p, "/control/center"))
            return "What needs attention now — blocked runs, failures, and recent outcomes.";
        if (p.Equals("/dashboard", StringComparison.OrdinalIgnoreCase))
            return "Redirects to Control Center.";
        if (p.Equals("/runs", StringComparison.OrdinalIgnoreCase))
            return "Run history and remediation. Use status=blocked for deferred blocked work.";
        if (p.Equals("/business-data", StringComparison.OrdinalIgnoreCase))
            return "Business collections for this instance. Customers is currently a demo/sandbox projection.";
        if (p.Equals("/config/inventory", StringComparison.OrdinalIgnoreCase))
            return "Search configuration records and recent activity, then open the canonical page.";
        if (p.Equals("/schedules", StringComparison.OrdinalIgnoreCase))
            return "Schedule definitions and firing.";
        if (p.Equals("/integrations", StringComparison.OrdinalIgnoreCase))
            return "Integration fleet overview.";
        if (p.Equals("/connections", StringComparison.OrdinalIgnoreCase))
            return "Connection instances and connector definitions.";
        if (p.Equals("/config", StringComparison.OrdinalIgnoreCase))
            return "Inventory, governance, attention, and system settings.";
        if (p.Equals("/execute", StringComparison.OrdinalIgnoreCase))
            return "Start operations and workflows.";
        if (p.Equals(DemoCustomerUiRoutes.List, StringComparison.OrdinalIgnoreCase)
            || NavPathMatching.IsPathUnder(p, DemoCustomerUiRoutes.List))
            return DemoCustomerUiHelpers.PageSubtitle;
        return null;
    }
}
