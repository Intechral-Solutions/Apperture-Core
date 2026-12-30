using System.Text.Json;
using Apperture.Core.Domain.Navigation;
using Apperture.Management.Ui.Shared.Navigation;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Shared.Tests;

public sealed class NavigationLinksTests
{
    [Theory]
    [InlineData("integration", "i1", null, "/integrations/i1")]
    [InlineData("integration", "i1", "configuration", "/integrations/i1/settings")]
    [InlineData("integration", "i1", "schedule-diagnostics", "/integrations/i1/schedule-diagnostics")]
    [InlineData("connection", "c1", null, "/connections/c1")]
    [InlineData("schedule", "s1", null, "/schedules/s1")]
    [InlineData("run", "r1", null, "/runs/r1")]
    [InlineData("application", "a1", null, "/config/applications/a1")]
    [InlineData("user", "u1", null, "/config/governance/users/u1")]
    [InlineData("user", "u1", "role-derived-access", "/config/governance/users/u1/role-derived-access")]
    [InlineData("role", "role-a", null, "/config/governance/roles/role-a")]
    [InlineData("run", "a b%", null, "/runs/a%20b%25")]
    [InlineData("module", "Apperture.Demo", null, "/modules/Apperture.Demo")]
    [InlineData("notification_definition", "platform.schedule.expected_run_missing", null, "/config/notifications/definitions/platform.schedule.expected_run_missing")]
    [InlineData("runtime_instance", "worker 1", null, "/runtimes/worker%201/controls/shutdown/requests")]
    [InlineData("shutdown_request", "worker 1~42", null, "/runtimes/worker%201/controls/shutdown/requests/42")]
    [InlineData("shutdown_request", "a~b~42", null, "/runtimes/a~b/controls/shutdown/requests/42")]
    public void An_item_link_leads_to_the_items_page(string type, string id, string? view, string expected)
    {
        NavigationLinks.TryResolve(new ItemLink(type, id, view), out var href).Should().BeTrue();
        href.Should().Be(expected);
    }

    [Fact]
    public void An_unknown_view_opens_the_items_main_page()
    {
        NavigationLinks.TryResolve(new ItemLink("run", "r1", "gone"), out var href).Should().BeTrue();
        href.Should().Be("/runs/r1");
    }

    [Theory]
    [InlineData("invoice", "x1")]
    [InlineData("Run", "x1")]
    [InlineData("run", "")]
    [InlineData("run", "../login")]
    [InlineData("run", "https://elsewhere.example")]
    [InlineData("run", "a/b")]
    [InlineData("run", "a?b=c")]
    public void An_unknown_type_or_unsafe_id_leads_nowhere(string type, string id)
    {
        NavigationLinks.TryResolve(new ItemLink(type, id), out var href).Should().BeFalse();
        href.Should().BeNull();
        ItemLink.TryCreate(type, id, null, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("user", "new")]
    [InlineData("user", "requests")]
    [InlineData("user", "from-entra")]
    [InlineData("user", "Requests")]
    [InlineData("role", "new")]
    [InlineData("application", "new")]
    [InlineData("integration", "new")]
    [InlineData("connection", "new")]
    [InlineData("schedule", "NEW")]
    public void An_id_that_names_another_page_leads_nowhere(string type, string id)
    {
        NavigationLinks.TryResolve(new ItemLink(type, id), out var href).Should().BeFalse();
        href.Should().BeNull();
    }

    [Theory]
    [InlineData("42")]
    [InlineData("~42")]
    [InlineData("worker~")]
    public void A_nested_item_without_both_ids_leads_nowhere(string id) =>
        NavigationLinks.TryResolve(new ItemLink("shutdown_request", id), out _).Should().BeFalse();

    [Fact]
    public void A_nested_id_survives_the_compact_form()
    {
        var link = new ItemLink("shutdown_request", ItemLink.NestedId("worker-1", "42"));

        ItemLink.TryParse(link.ToCompact(), out var parsed).Should().BeTrue();
        parsed.Should().Be(link);
    }

    [Fact]
    public void A_target_leads_to_its_item_or_its_page()
    {
        NavigationLinks.TryResolve(LinkTarget.ToItem("run", "r1"), out var item).Should().BeTrue();
        item.Should().Be("/runs/r1");
        NavigationLinks.TryResolve(
            LinkTarget.ToPage(PageKeys.StartWorkflow, new PageLinkFilter("moduleId", "m"), new PageLinkFilter("workflowId", "w 1")),
            out var page).Should().BeTrue();
        page.Should().Be("/workflows/start?moduleId=m&workflowId=w%201");

        NavigationLinks.TryResolve((LinkTarget?)null, out _).Should().BeFalse();
        NavigationLinks.TryResolve(new LinkTarget(), out _).Should().BeFalse();
        NavigationLinks.TryResolve(LinkTarget.ToItem("invoice", "x1"), out _).Should().BeFalse();
    }

    [Fact]
    public void A_target_survives_json()
    {
        foreach (var target in new[] { LinkTarget.ToItem("run", "r1"), LinkTarget.ToPage(PageKeys.Runs, new PageLinkFilter("status", "failed")) })
        {
            var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            JsonSerializer.Deserialize<LinkTarget>(JsonSerializer.Serialize(target, web), web).Should().BeEquivalentTo(target);
        }
    }

    [Fact]
    public void An_empty_filter_entry_is_ignored()
    {
        var link = JsonSerializer.Deserialize<PageLink>("""{"PageKey":"runs","Filters":[null,{"Name":"status","Value":"failed"},{}]}""");

        NavigationLinks.TryResolve(link, out var href).Should().BeTrue();
        href.Should().Be("/runs?status=failed");
    }

    [Fact]
    public void A_missing_link_leads_nowhere()
    {
        NavigationLinks.TryResolve((ItemLink?)null, out _).Should().BeFalse();
        NavigationLinks.TryResolve((PageLink?)null, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("run", "r1", null)]
    [InlineData("integration", "ndef_1.a-b", "schedules")]
    [InlineData("user", "a~b c%&=+é", null)]
    public void The_compact_form_reads_back_the_same(string type, string id, string? view)
    {
        ItemLink.TryCreate(type, id, view, out var link).Should().BeTrue();

        ItemLink.TryParse(link!.ToCompact(), out var parsed).Should().BeTrue();
        parsed.Should().Be(link);
    }

    [Fact]
    public void The_compact_form_is_short_and_plain() =>
        new ItemLink("integration", "i1", "runs").ToCompact().Should().Be("integration~i1~runs");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("run")]
    [InlineData("run~")]
    [InlineData("~r1")]
    [InlineData("run~r1~")]
    [InlineData("run~r1~a~b")]
    [InlineData("run~..%2F..%2Flogin")]
    [InlineData("run~r1~Not A View")]
    [InlineData("invoice~x1")]
    public void A_damaged_compact_form_is_ignored(string? compact)
    {
        ItemLink.TryParse(compact, out var link).Should().BeFalse();
        link.Should().BeNull();
    }

    [Fact]
    public void Ids_have_a_length_limit()
    {
        ItemLink.IsSafeId(new string('a', ItemLink.MaxIdLength)).Should().BeTrue();
        ItemLink.IsSafeId(new string('a', ItemLink.MaxIdLength + 1)).Should().BeFalse();
    }

    [Fact]
    public void Links_survive_json()
    {
        var item = new ItemLink("run", "r1");
        JsonSerializer.Deserialize<ItemLink>(JsonSerializer.Serialize(item)).Should().Be(item);

        var page = new PageLink(PageKeys.Runs, [new PageLinkFilter("status", "failed")]);
        JsonSerializer.Deserialize<PageLink>(JsonSerializer.Serialize(page)).Should().BeEquivalentTo(page);
    }

    [Fact]
    public void A_page_link_keeps_declared_filters_and_drops_the_rest()
    {
        var link = new PageLink(PageKeys.Runs,
        [
            new PageLinkFilter("status", "failed"),
            new PageLinkFilter("createdFrom", "2026-01-01T00:00:00+00:00"),
            new PageLinkFilter("integrationId", " "),
            new PageLinkFilter("returnUrl", "https://elsewhere.example"),
        ]);

        NavigationLinks.TryResolve(link, out var href).Should().BeTrue();
        href.Should().Be("/runs?status=failed&createdFrom=2026-01-01T00%3A00%3A00%2B00%3A00");
    }

    [Theory]
    [InlineData("nowhere")]
    [InlineData("runs.detail")]
    public void A_page_link_to_an_unknown_page_or_an_items_page_leads_nowhere(string key) =>
        NavigationLinks.TryResolve(new PageLink(key), out _).Should().BeFalse();
}
