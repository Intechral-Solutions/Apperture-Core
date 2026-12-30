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
    // Pages from before sign-in. Nobody wants to go back to them.
    private static readonly string[] SignInPages = ["login", "login.local", "access-request"];

    private readonly NavigationManager _navigation;
    private string _current;
    private string? _previous;
    private bool _currentUnavailable;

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
    public void MarkCurrentUnavailable()
    {
        Observe(_navigation.Uri);
        _currentUnavailable = true;
    }

    public void Dispose() => _navigation.LocationChanged -= OnLocationChanged;

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => Observe(e.Location);

    private void Observe(string uri)
    {
        var next = Address(uri);
        // A changed filter is the same page.
        if (PathOf(next) != PathOf(_current))
        {
            if (!_currentUnavailable && CanGoBackTo(_current))
                _previous = _current;
            _currentUnavailable = false;
        }

        _current = next;
    }

    // An old address only forwards to the page that replaced it, so going back to it would lead straight here again.
    private static bool CanGoBackTo(string address) =>
        NavigationRegistry.Match(PathOf(address)) is { AliasOf: null } page && !SignInPages.Contains(page.Key);

    private string Address(string uri) => "/" + _navigation.ToBaseRelativePath(uri);

    private static string PathOf(string address) => address.Split('?', '#')[0];
}
