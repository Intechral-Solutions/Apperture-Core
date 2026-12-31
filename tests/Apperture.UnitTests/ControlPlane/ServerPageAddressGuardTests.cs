using System.Text.RegularExpressions;
using Apperture.Management.Ui.Shared.Navigation;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.ControlPlane;

/// <summary>
/// Server code names an item or a page (<c>LinkTarget</c>) and leaves the address to the client. This fails on server
/// source that writes the address of a page itself.
/// </summary>
public sealed partial class ServerPageAddressGuardTests
{
    /// <summary>The only server files that may hold a page address, and why.</summary>
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["Apperture.ControlPlane.Security/AccountSecurityLinkBuilder.cs"] = "emailed account links, opened before sign-in",
        ["Apperture.Management.Host/EntraLinkFlowConstants.cs"] = "where the sign-in flow returns to",
        ["Apperture.Management.Ui.Server/Program.cs"] = "address prefixes the UI host serves",
        ["Apperture.Core.Application/PlatformEvents/ModuleSignalRegistry.cs"] = "the source name of an event, not a page",
        ["Apperture.Core.Application/Notifications/ExpectedRunMissingNotificationDefinitionSeed.cs"] =
            "the stored action address of the built-in notification, until notifications carry item links",
    };

    [Fact]
    public void Server_code_does_not_write_page_addresses()
    {
        var found = ServerSource().SelectMany(f => PageAddresses(f.Text).Select(a => (f.Path, Address: a))).ToList();

        found.Where(f => !IsAllowed(f.Path)).Select(f => $"{f.Path}: {f.Address}")
            .Should().BeEmpty("server code sends a LinkTarget, and NavigationLinks finds the address");
        Allowed.Keys.Where(a => !found.Any(f => f.Path.EndsWith(a, StringComparison.Ordinal)))
            .Should().BeEmpty("an exception that is no longer needed is removed");
    }

    [Theory]
    [InlineData("""Href = $"/runs/{run.RunId}",""", true)]
    [InlineData("""Href = "/runs/" + id,""", true)]
    [InlineData("""Href = "/runs?status=blocked",""", true)]
    [InlineData("""Href = $"/integrations/{Uri.EscapeDataString(id)}/schedules",""", true)]
    [InlineData("""Url = $"{_baseUrl}/config/notifications/diagnostics",""", true)]
    [InlineData("""{"actionUrl": "/integrations/{{integration.id}}/schedule-diagnostics"}""", true)]
    [InlineData("""// see "/runs/r1" """, false)]
    [InlineData("""[HttpGet("api/runs/{runId}")]""", false)]
    [InlineData("""Path = "/health";""", false)]
    [InlineData("""Root = "/";""", false)]
    public void The_guard_recognises_a_page_address(string line, bool isAddress) =>
        PageAddresses(line).Any().Should().Be(isAddress);

    private static IEnumerable<string> PageAddresses(string source)
    {
        foreach (var line in source.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)))
        {
            foreach (Match literal in Literal().Matches(line))
            {
                // An inserted value stands for one path segment, or for the host in front of the path.
                var text = Inserted().Replace(literal.Groups[1].Value, "x");
                if (Address().Match(text) is not { Success: true } address)
                    continue;

                var path = address.Groups[1].Value.TrimEnd('/');
                if (path.Length > 0 && NavigationRegistry.Match(path) is not null)
                    yield return literal.Groups[1].Value;
            }
        }
    }

    private static bool IsAllowed(string path) => Allowed.Keys.Any(a => path.EndsWith(a, StringComparison.Ordinal));

    private static IEnumerable<(string Path, string Text)> ServerSource()
    {
        var root = Path.Combine(RepoRoot(), "src");
        string[] skipped =
        [
            "/obj/", "/bin/", "/Migrations/", // built output, and stored history that no longer changes
            "/Apperture.Management.Ui.Client/", "/Apperture.Management.Ui.Shared/", "/Apperture.Management.Client/", // the client
        ];

        var files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => f.Replace('\\', '/'))
            .Where(f => !skipped.Any(s => f.Contains(s, StringComparison.Ordinal)))
            .ToList();
        files.Should().NotBeEmpty();
        return files.Select(f => (f, File.ReadAllText(f)));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Apperture.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (Apperture.slnx) not found.");
    }

    [GeneratedRegex("\"([^\"]*)\"")]
    private static partial Regex Literal();

    [GeneratedRegex(@"\{+[^{}]*(\}+|$)")]
    private static partial Regex Inserted();

    [GeneratedRegex(@"^x?(/[^?#\s\\]*)")]
    private static partial Regex Address();
}
