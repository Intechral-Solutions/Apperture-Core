using Apperture.Management.Ui.Shared.Navigation;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;

namespace Apperture.Management.Ui.Client.Services;

/// <summary>
/// Remembers the page the person was on before this one, in this tab. It is empty when the page was opened directly,
/// for example from an email. The shell creates it before any page loads.
/// </summary>
public sealed class PreviousPageService : IDisposable
{
    // Pages from before sign-in, and the page that only forwards to an item. Nobody wants to go back to them.
    private static readonly string[] PassedThrough = ["login", "login.local", "access-request", "open"];

    private readonly NavigationManager _navigation;
    private string _current;
    private string? _previous;
    private string? _unavailable;

    public PreviousPageService(NavigationManager navigation)
    {
        _navigation = navigation;
        _current = Address(navigation.Uri);
        navigation.LocationChanged += OnLocationChanged;
    }

    /// <summary>The previous page's address inside the application, or null.</summary>
    public string? Href
    {
        get
        {
            // The router can draw the new page before this service hears about the navigation.
            Observe(_navigation.Uri);
            return _previous is not null && PathOf(_previous) != PathOf(_current) ? _previous : null;
        }
    }

    /// <summary>The page on screen has nothing to show, so nobody should be sent back to it.</summary>
    /// <returns>What to pass to <see cref="ClearUnavailable"/> when the page shows its item after all.</returns>
    public string MarkCurrentUnavailable()
    {
        Observe(_navigation.Uri);
        return _unavailable = PathOf(_current);
    }

    /// <summary>The page at <paramref name="path"/> no longer shows the message.</summary>
    public void ClearUnavailable(string path)
    {
        // Leaving the page removes the message too, and that must still count as leaving an unavailable page.
        Observe(_navigation.Uri);
        if (_unavailable == path)
            _unavailable = null;
    }

    public void Dispose() => _navigation.LocationChanged -= OnLocationChanged;

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => Observe(e.Location);

    private void Observe(string uri)
    {
        var next = Address(uri);
        // A changed filter is the same page.
        if (PathOf(next) != PathOf(_current))
        {
            if (PathOf(_current) != _unavailable && CanGoBackTo(_current))
                _previous = _current;
            _unavailable = null;
        }

        _current = next;
    }

    // An old address only forwards to the page that replaced it, so going back to it would lead straight here again.
    private static bool CanGoBackTo(string address) =>
        NavigationRegistry.Match(PathOf(address)) is { AliasOf: null } page && !PassedThrough.Contains(page.Key);

    private string Address(string uri) => "/" + _navigation.ToBaseRelativePath(uri);

    private static string PathOf(string address) => address.Split('?', '#')[0];
}
