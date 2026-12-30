using System.Net;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Molecules;
using Apperture.Management.Ui.Client.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>The one message for an item that cannot be shown, and the way on that it offers.</summary>
public sealed class ItemUnavailableRenderTests : BunitContext
{
    private readonly StubHttpMessageHandler _http = new();

    public ItemUnavailableRenderTests() => Services.AddItemUnavailable(_http);

    private NavigationManager Nav => Services.GetRequiredService<NavigationManager>();

    private IRenderedComponent<ItemUnavailable> RenderMessage(ItemReadStatus status, Action? onRetry = null) =>
        Render<ItemUnavailable>(p => p
            .Add(c => c.Item, "run")
            .Add(c => c.Status, status)
            .Add(c => c.OnRetry, onRetry ?? (() => { })));

    private async Task LoadMenusAsync(string json)
    {
        _http.Respond("menus", HttpStatusCode.OK, json);
        await Services.GetRequiredService<DomainMenuService>().LoadMenusAsync();
    }

    [Fact]
    public async Task A_missing_item_offers_its_list_when_the_menu_has_it()
    {
        await LoadMenusAsync("""{"Integrations":{"items":[{"text":"All Runs","href":"/runs"}]}}""");
        Nav.NavigateTo("/runs/r1");

        var message = RenderMessage(ItemReadStatus.Missing);

        message.Markup.Should().Contain("This run is no longer available.");
        message.Find("a").GetAttribute("href").Should().Be("/runs");
        message.Find("a").TextContent.Should().Be("Go to All Runs");
        message.FindAll("button").Should().BeEmpty();
    }

    [Fact]
    public async Task A_missing_item_offers_no_list_the_person_may_not_open()
    {
        await LoadMenusAsync("""{"Integrations":{"items":[{"text":"Integrations","href":"/integrations"}]}}""");
        Nav.NavigateTo("/runs/r1");

        RenderMessage(ItemReadStatus.Missing).FindAll("a").Should().BeEmpty();
    }

    [Fact]
    public void A_refused_item_leads_back_to_the_previous_page()
    {
        Nav.NavigateTo("/runs?status=failed");
        Services.GetRequiredService<PreviousPageService>();
        Nav.NavigateTo("/runs/r1");

        var message = RenderMessage(ItemReadStatus.Forbidden);

        message.Markup.Should().Contain("You do not have permission to view this run.");
        message.Find("a").GetAttribute("href").Should().Be("/runs?status=failed");
        message.Find("a").TextContent.Should().Be("Go back");
    }

    [Fact]
    public void Going_back_is_right_even_when_the_page_is_drawn_before_the_service_hears_of_it()
    {
        Nav.NavigateTo("/schedules");
        string? drawn = null;
        PreviousPageService? previous = null;
        // Subscribed first, as the router is.
        Nav.LocationChanged += (_, _) => drawn = previous?.Href;
        previous = Services.GetRequiredService<PreviousPageService>();
        Nav.NavigateTo("/runs");

        Nav.NavigateTo("/connections/c1");

        drawn.Should().Be("/runs");
    }

    [Fact]
    public void A_refused_page_is_not_a_page_to_go_back_to()
    {
        Nav.NavigateTo("/runs");
        Services.GetRequiredService<PreviousPageService>();
        Nav.NavigateTo("/runs/r1");
        RenderMessage(ItemReadStatus.Forbidden);

        Nav.NavigateTo("/runs/r2");

        RenderMessage(ItemReadStatus.Forbidden).Find("a").GetAttribute("href").Should().Be("/runs");
    }

    [Fact]
    public void A_page_that_shows_its_item_after_all_can_be_gone_back_to()
    {
        Nav.NavigateTo("/runs");
        var previous = Services.GetRequiredService<PreviousPageService>();
        Nav.NavigateTo("/runs/r1");
        RenderMessage(ItemReadStatus.Forbidden).Instance.Dispose();

        Nav.NavigateTo("/schedules/s1");

        previous.Href.Should().Be("/runs/r1");
    }

    [Fact]
    public void A_refused_item_opened_directly_leads_to_the_first_area()
    {
        Nav.NavigateTo("/runs/r1");

        RenderMessage(ItemReadStatus.Forbidden).Find("a").GetAttribute("href").Should().Be("/control/center");
    }

    [Fact]
    public void A_failed_read_can_be_tried_again()
    {
        var retries = 0;
        var message = RenderMessage(ItemReadStatus.Failed, () => retries++);

        message.Markup.Should().Contain("This run could not be loaded.");
        message.FindAll("a").Should().BeEmpty();
        message.Find("button").Click();

        retries.Should().Be(1);
    }

    [Fact]
    public void The_changed_notice_shows_its_sentence_and_nothing_when_there_is_none()
    {
        Render<ItemChangedNotice>(p => p.Add(c => c.Message, "This request was already approved.")).Markup
            .Should().Contain("This request was already approved.");
        Render<ItemChangedNotice>(p => p.Add(c => c.Message, (string?)null)).Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    public void The_previous_page_ignores_filters_sign_in_and_forwarding_addresses()
    {
        Nav.NavigateTo("/login");
        var previous = Services.GetRequiredService<PreviousPageService>();
        previous.Href.Should().BeNull("nothing came before");

        Nav.NavigateTo("/runs");
        previous.Href.Should().BeNull("nobody goes back to signing in");

        Nav.NavigateTo("/runs?status=failed");
        previous.Href.Should().BeNull("a changed filter is the same page");

        Nav.NavigateTo("/schedules");
        previous.Href.Should().Be("/runs?status=failed");

        Nav.NavigateTo("/dashboard");
        previous.Href.Should().Be("/schedules");

        Nav.NavigateTo("/control/center");
        previous.Href.Should().Be("/schedules", "an old address only forwards, so going back to it would lead here again");
    }
}
