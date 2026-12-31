using Apperture.Management.Ui.Shared.Navigation;
using Microsoft.AspNetCore.Components;

namespace Apperture.Management.Ui.Client.Services;

public static class NavigationTrailExtensions
{
    /// <summary>
    /// Opens <paramref name="href"/> from the current page, as <c>TrailLink</c> does. Use it for a row click, for a
    /// page's own filters and after an action. <c>NavigateTo</c> starts a fresh trail.
    /// </summary>
    public static void FollowTo(this NavigationManager navigation, string href, bool replace = false) =>
        navigation.NavigateTo(NavigationTrail.Follow(navigation.Uri, href), replace: replace);
}
