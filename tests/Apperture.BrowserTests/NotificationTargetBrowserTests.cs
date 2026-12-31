using System.Web;
using Apperture.BrowserTests.Infrastructure;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Identity;
using Apperture.Core.Domain.Navigation;
using Apperture.Core.Domain.Notifications;
using Apperture.Persistence.SqlServer;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit;

namespace Apperture.BrowserTests;

/// <summary>Opening the item a notification is about in the running application: the bell, the inbox and the link in an email.</summary>
[Collection(BrowserHarnessCollection.Name)]
public sealed class NotificationTargetBrowserTests(BrowserHarness harness)
{
    private const string DefinitionId = NotificationDefinitionIds.PlatformScheduleExpectedRunMissing;
    private const string Definition = "/config/notifications/definitions/" + DefinitionId;

    /// <summary>The id has a dot, which the UI host would otherwise take for a file.</summary>
    private static readonly string EmailLink = ItemOpenPath.For(new ItemLink(ItemTypes.NotificationDefinition, DefinitionId));

    [BrowserFact]
    public async Task The_bell_and_the_inbox_open_the_item()
    {
        await harness.ResetAsync();
        var subject = await ReceiveNotificationAsync();
        await using var context = await harness.NewContextAsync();
        await harness.SignInAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(harness.Origins.Ui + "/connections");
        await page.WaitForShellAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Notifications", Exact = true }).ClickAsync();
        await page.Locator(".ui-personal-notification-menu__panel button", new() { HasText = subject }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == Definition);
        new Uri(page.Url).Query.Should().NotContain("trail=", "the bell starts afresh");

        await page.GotoAsync(harness.Origins.Ui + "/me/notifications");
        await page.Locator(".ui-inbox-list__open", new() { HasText = subject }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == Definition);
        new Uri(page.Url).Query.Should().Contain("trail=", "the inbox is the way back");
    }

    [BrowserFact]
    public async Task The_link_in_an_email_opens_the_item_for_someone_signed_in()
    {
        await harness.ResetAsync();
        await using var context = await harness.NewContextAsync();
        await harness.SignInAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("about:blank");

        await page.GotoAsync(harness.Origins.Ui + EmailLink);
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == Definition);
        await page.WaitForShellAsync();

        await page.GoBackAsync();
        page.Url.Should().Be("about:blank", "the item took the place of the link");

        await page.GotoAsync(harness.Origins.Ui + "/open/gone/x1");
        await page.WaitForTextAsync("This item is no longer available.");
    }

    [BrowserFact]
    public async Task The_link_in_an_email_survives_signing_in()
    {
        await harness.ResetAsync();
        await using var context = await harness.NewContextAsync();
        var page = await context.NewPageAsync();

        await page.GotoAsync(harness.Origins.Ui + EmailLink);
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/login", StringComparison.Ordinal));
        var kept = HttpUtility.ParseQueryString(new Uri(page.Url).Query)["returnUrl"];
        kept.Should().Be(EmailLink);

        await page.GotoAsync($"{harness.Origins.Ui}/login/local?returnUrl={Uri.EscapeDataString(kept!)}");
        await page.Locator("#local-login-username").FillAsync(BrowserHarness.OperatorUsername);
        await page.Locator("#local-login-password").FillAsync(HarnessSeeding.Passphrase);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == Definition);
    }

    /// <summary>Puts one notification about the built-in definition in the operator's inbox and returns its subject.</summary>
    private async Task<string> ReceiveNotificationAsync()
    {
        await using var scope = harness.Host.LiveServices.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<IUserRepository>()
            .GetByIdentityLinkAsync(IdentitySource.Local, BrowserHarness.OperatorUsername);
        var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();
        var id = Guid.NewGuid().ToString("N")[..12];
        var subject = "Browser check " + id;
        var now = DateTimeOffset.UtcNow;
        db.NotificationInstances.Add(new NotificationInstanceEntity
        {
            Id = "ninst_" + id,
            NotificationDefinitionId = DefinitionId,
            NotificationKind = "activation",
            Status = "pending",
            InstanceDedupeKey = id,
            RenderedSubject = subject,
            RenderedSummary = subject,
            RenderedBodyText = "Body",
            TargetType = ItemTypes.NotificationDefinition,
            TargetId = DefinitionId,
            TemplateVersionHash = "h",
            RenderContextJson = "{}",
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        db.NotificationUserInboxItems.Add(new NotificationUserInboxItemEntity
        {
            Id = "inbox_" + id,
            NotificationInstanceId = "ninst_" + id,
            PrincipalUserId = user!.Id.Value,
            SourceRecipientKind = "principal",
            SourceRecipientRef = user.Id.Value,
            CreatedAtUtc = now,
        });
        await db.SaveChangesAsync();
        return subject;
    }
}
