using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Shared.Tests;

/// <summary>
/// A page opens another page with the shared link, so the trail is never lost. Menus, search and sign-in pages use a
/// plain link on purpose: they start afresh.
/// </summary>
public sealed class PageLinkSourceTests
{
    /// <summary>Components that start a fresh trail, or that draw the trail and the shared link themselves.</summary>
    private static readonly string[] PlainAnchors =
    [
        "Atoms/TrailLink.razor",
        "Molecules/ManagementBreadcrumbs.razor",

        // Menus.
        "Molecules/AccountSectionNav.razor",
        "Molecules/ControlPanelNavNode.razor",
        "Molecules/NavRailItem.razor",
        "Molecules/UserAccountMenu.razor",
        "Molecules/ViewSelector.razor",
        "Organisms/ControlPanel.razor",
        "Organisms/PersonalNotificationMenu.razor",

        // Leaves an item that cannot be shown, or the chosen view of a list.
        "Molecules/ItemUnavailable.razor",
        "Molecules/ResourceContextViewNotices.razor",

        // Sign-in, and the pages shown before it.
        "Molecules/LocalLoginFormSection.razor",
        "Pages/AccessRequest.razor",
        "Pages/Account/AccountForgotPassword.razor",
        "Pages/Account/AccountResetPassword.razor",
        "Pages/Account/AccountSetupPassword.razor",
        "Pages/Account/AccountVerifyEmail.razor",
        "Pages/Config/Auth/AuthOverview.razor",
        "Pages/Login.razor",
        "Pages/LoginLocal.razor",
    ];

    [Fact]
    public void Pages_link_to_pages_with_the_shared_link()
    {
        var found = Sources("*.razor")
            .Where(s => Regex.IsMatch(s.Text, @"<(a|NavLink)\s"))
            .Select(s => s.Path);

        found.Should().BeEquivalentTo(
            PlainAnchors,
            "a page uses TrailLink or DrillInLink. A menu that starts a fresh trail is added to the list above");
    }

    [Fact]
    public void Pages_move_to_pages_with_FollowTo()
    {
        var offenders = Sources("*.razor")
            .Where(s => s.Path.StartsWith("Pages/", StringComparison.Ordinal))
            .SelectMany(s => Regex.Matches(s.Text, @"\bNav\w*\.NavigateTo\((?<call>[^;]*);")
                .Where(m => !Regex.IsMatch(m.Groups["call"].Value, @"\b(forceLoad|replace): true"))
                .Select(m => $"{s.Path}: {m.Value}"));

        offenders.Should().BeEmpty("NavigateTo drops the trail. It is for redirects and for leaving the app");
    }

    [Fact]
    public void Pages_have_no_back_link_of_their_own()
    {
        var offenders = Sources("*.razor")
            .Where(s => !PlainAnchors.Contains(s.Path))
            .SelectMany(s => Regex.Matches(s.Text, @">\s*(←|&larr;|Back to )[^<]*<").Select(m => $"{s.Path}: {m.Value}"));

        offenders.Should().BeEmpty("the nearest crumb leads back");
    }

    private static IEnumerable<(string Path, string Text)> Sources(string pattern)
    {
        var root = Path.Combine(FindRepoRoot(), "src", "Apperture.ControlPlane", "Apperture.Management.Ui.Client");
        return Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Select(f => (Path: Path.GetRelativePath(root, f).Replace('\\', '/'), File: f))
            .Where(f => !f.Path.StartsWith("obj/", StringComparison.Ordinal) && !f.Path.StartsWith("bin/", StringComparison.Ordinal))
            .Select(f => (f.Path, File.ReadAllText(f.File)));
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
                return dir.FullName;
        }

        throw new InvalidOperationException("Could not find the repository root.");
    }
}
