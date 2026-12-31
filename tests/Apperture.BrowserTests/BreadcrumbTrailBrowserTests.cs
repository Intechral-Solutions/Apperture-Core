using Apperture.BrowserTests.Infrastructure;
using Apperture.Core.Application;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;

namespace Apperture.BrowserTests;

/// <summary>The trail in the running application: following links, reloading, going back, and on a phone.</summary>
[Collection(BrowserHarnessCollection.Name)]
public sealed class BreadcrumbTrailBrowserTests(BrowserHarness harness)
{
    private const string UserAddress = "/config/governance/users/";
    private const string RoleAddress = "/config/governance/roles/" + BootstrapConstants.PlatformAdminRoleId;

    [BrowserFact]
    public async Task The_trail_follows_links_survives_a_reload_and_leads_back()
    {
        await harness.ResetAsync();
        await using var context = await harness.NewContextAsync();
        await harness.SignInAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(harness.Origins.Ui + "/config/governance/users");

        // From the list to a user stays inside the list.
        await page.Locator("tbody tr", new() { HasText = BrowserHarness.OperatorUsername }).Locator(".ui-user-ref a").ClickAsync();
        await TrailBecomesAsync(page, crumbs => crumbs.Count == 4 && crumbs[..3].SequenceEqual(["Config", "/Governance", "/Users"]));
        var user = (await CrumbsAsync(page))[3][1..];

        // From the user to a role is "opened from", and the user is called by name.
        await page.Locator($"main a[href^='{RoleAddress}'], a.font-mono[href^='{RoleAddress}']").First.ClickAsync();
        string[] opened = ["Config", "/Governance", "/Users", "/" + user, ">Platform Administrator"];
        await TrailBecomesAsync(page, crumbs => crumbs.SequenceEqual(opened));
        new Uri(page.Url).Query.Should().Contain("trail=user~").And.NotContain(user, "the address holds no name");

        await page.ReloadAsync();
        await TrailBecomesAsync(page, crumbs => crumbs.SequenceEqual(opened));

        // On a phone only the way back remains.
        await page.SetViewportSizeAsync(390, 800);
        await TrailBecomesAsync(page, crumbs => crumbs.SequenceEqual(["/" + user]));
        await page.Locator(".ui-breadcrumbs a:visible").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith(UserAddress, StringComparison.Ordinal));
        await page.SetViewportSizeAsync(1280, 900);
        await TrailBecomesAsync(page, crumbs => crumbs.SequenceEqual(["Config", "/Governance", "/Users", "/" + user]));
        new Uri(page.Url).Query.Should().NotContain("trail=");
    }

    /// <summary>The crumbs in view. "/" stands for inside and "&gt;" for opened from.</summary>
    private static async Task<List<string>> CrumbsAsync(IPage page) =>
        [.. await page.Locator(".ui-breadcrumbs__item:visible").EvaluateAllAsync<string[]>("""
            items => items.map(i => (i.querySelector('.ui-breadcrumbs__arrow') ? '>' : i.querySelector('.ui-breadcrumbs__sep') ? '/' : '')
                + i.querySelector('.truncate').textContent.trim())
            """)];

    private static async Task TrailBecomesAsync(IPage page, Func<List<string>, bool> expected)
    {
        List<string> last = [];
        for (var i = 0; i < 300; i++)
        {
            last = await CrumbsAsync(page);
            if (expected(last))
                return;
            await Task.Delay(100);
        }

        Assert.Fail($"The trail at {page.Url} was: {string.Join(" ", last)}");
    }
}
