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

        // Leaves an item that cannot be shown.
        "Molecules/ItemUnavailable.razor",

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

    /// <summary>Files that open a page without the trail: menus, sign-in, addresses that only redirect, and the guard, which goes on to an address that has its trail already.</summary>
    private static readonly string[] FreshStarts =
    [
        "AuthRouteGate.razor",
        "Molecules/UnsavedChangesGuard.razor",
        "Molecules/UserAccountMenu.razor",
        "Organisms/NavRail.razor",
        "Organisms/PersonalNotificationMenu.razor",
        "Pages/Account/AccountRedirect.razor",
        "Pages/Config/Inventory.razor",
        "Pages/Config/Security/SignInExperienceRedirect.razor",
        "Pages/Control/BlockedWork.razor",
        "Pages/Dashboard/DashboardHome.razor",
        "Pages/Demo/DemoCustomersLegacyRedirect.razor",
        "Pages/Governance/GovernanceRedirects.razor",
        "Pages/OpenItem.razor",
        "Pages/OperatorLanding.razor",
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
        // A full load leaves the application, so there is no trail to keep.
        var found = Sources("*.razor")
            .Where(s => Regex.Matches(s.Text, @"\bNav\w*\.NavigateTo\((?<call>[^;]*);")
                .Any(m => !m.Groups["call"].Value.Contains("forceLoad: true", StringComparison.Ordinal)))
            .Select(s => s.Path);

        found.Should().BeEquivalentTo(FreshStarts, "NavigateTo drops the trail. A page uses FollowTo");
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
