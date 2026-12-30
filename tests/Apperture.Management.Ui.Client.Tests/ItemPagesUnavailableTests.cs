using System.Net;
using System.Reflection;
using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Pages.Attention;
using Apperture.Management.Ui.Client.Services;
using Apperture.Management.Ui.Shared.Options;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>
/// Every page about one item, opened through the real client against a server that refuses, has lost, or cannot read the
/// item. Each shows the one shared message and never the server's own text.
/// </summary>
public sealed class ItemPagesUnavailableTests : BunitContext
{
    private const string ServerText = "raw server text 7f3a";

    /// <summary>Page component name, its address, and what the page calls the item.</summary>
    private static readonly (string Page, string Address, string Item)[] Pages =
    [
        ("RunDetail", "/runs/x1", "run"),
        ("ConnectionDetail", "/connections/x1", "connection"),
        ("ScheduleDetail", "/schedules/x1", "schedule"),
        ("IntegrationDetail", "/integrations/x1", "integration"),
        ("IntegrationSettings", "/integrations/x1/settings", "integration"),
        ("IntegrationConnections", "/integrations/x1/connections", "integration"),
        ("IntegrationRuns", "/integrations/x1/runs", "integration"),
        ("IntegrationSchedules", "/integrations/x1/schedules", "integration"),
        ("IntegrationScheduleDiagnostics", "/integrations/x1/schedule-diagnostics", "integration"),
        ("IntegrationNotifications", "/integrations/x1/notifications", "integration"),
        ("IntegrationNotificationDefinitionCreate", "/integrations/x1/notifications/definitions/new", "integration"),
        ("UserDetail", "/config/governance/users/x1", "user"),
        ("UserEffectiveAccess", "/config/governance/users/x1/role-derived-access", "user"),
        ("RoleDetail", "/config/governance/roles/x1", "role"),
        ("ModuleDetail", "/modules/x1", "module"),
        ("ComponentDetail", "/components/connector/x1", "component"),
        ("ApplicationDetail", "/config/applications/x1", "application"),
        ("ManagedContactEditor", "/config/contacts/x1", "contact"),
        ("NotificationDefinitionDetail", "/config/notifications/definitions/x1", "notification definition"),
        ("NotificationDefinitionEdit", "/config/notifications/definitions/x1/edit", "notification definition"),
        ("NotificationInstanceDetail", "/config/notifications/instances/x1", "notification"),
        ("AttentionContactGroupDetail", "/attention/operational-teams/x1", "operational team"),
        ("DemoCustomerDetail", "/business-data/customers/x1", "customer"),
        ("DemoCustomerActivity", "/business-data/customers/x1/activity", "customer"),
        ("RuntimeShutdownRequestsList", "/runtimes/x1/controls/shutdown/requests", "runtime"),
        ("RuntimeShutdownRequests", "/runtimes/x1/controls/shutdown/requests/7", "shutdown request"),
    ];

    /// <summary>Pages with an id in the address that are not about one item.</summary>
    private static readonly string[] NotItemPages =
    [
        "EntraDirectoryUsers", "EntraDirectoryGroups", // search tools over an outside directory
        "NestedNavDemo", // developer sample
    ];

    private static readonly Assembly Ui = typeof(AttentionContactGroupDetail).Assembly;

    private readonly FixedStatusHandler _server = new();

    public static TheoryData<string, HttpStatusCode> Cases
    {
        get
        {
            var data = new TheoryData<string, HttpStatusCode>();
            foreach (var (page, _, _) in Pages)
            {
                data.Add(page, HttpStatusCode.NotFound);
                data.Add(page, HttpStatusCode.Forbidden);
                data.Add(page, HttpStatusCode.InternalServerError);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void An_item_page_explains_why_the_item_is_not_shown(string page, HttpStatusCode status)
    {
        var (_, address, item) = Pages.Single(p => p.Page == page);
        _server.Status = status;

        var cut = Open(page, address);

        cut.WaitForAssertion(() => cut.Markup.Should().Contain(status switch
        {
            HttpStatusCode.NotFound => $"This {item} is no longer available.",
            HttpStatusCode.Forbidden => $"You do not have permission to view this {item}.",
            _ => $"This {item} could not be loaded.",
        }));
        cut.Markup.Should().NotContain(ServerText);
        cut.FindAll(".ui-state-panel").Should().ContainSingle("one message, not one for each part of the page");
        if (status != HttpStatusCode.InternalServerError)
            return;

        var before = _server.Requests;
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Retry").Click();
        cut.WaitForAssertion(() => _server.Requests.Should().BeGreaterThan(before, "Retry reads the item again"));
    }

    [Fact]
    public void Every_page_with_an_id_in_its_address_is_covered()
    {
        var withId = Ui.GetTypes()
            .Where(t => t.GetCustomAttributes<RouteAttribute>().Any(r => r.Template.Contains('{')))
            .Where(t => !IsRedirect(t))
            .Select(t => t.Name)
            .Except(NotItemPages);

        withId.Should().BeEquivalentTo(Pages.Select(p => p.Page));
    }

    // Old addresses that only forward to the page that replaced them.
    private static bool IsRedirect(Type page) => page.Name.Contains("Redirect", StringComparison.Ordinal);

    private IRenderedComponent<IComponent> Open(string page, string address)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var capabilities = new Mock<IOperatorCapabilitiesService>();
        capabilities.Setup(c => c.GetCapabilitiesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(EveryCapability());

        Services.AddLogging();
        Services.AddOptions<ShellUiOptions>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddAppertureShellServices();
        Services.AddItemUnavailable();
        Services.AddSingleton<IManagementClient>(
            new ManagementClient(new HttpClient(_server) { BaseAddress = new Uri("https://api.example/api/") }));
        Services.AddSingleton(capabilities.Object);
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);

        var type = Ui.GetTypes().Single(t => t.Name == page && t.GetCustomAttributes<RouteAttribute>().Any());
        return Render<IComponent>(builder =>
        {
            builder.OpenComponent(0, type);
            foreach (var (name, value) in RouteValues(type, address))
                builder.AddAttribute(1, name, value);
            builder.CloseComponent();
        });
    }

    private static IEnumerable<(string Name, string Value)> RouteValues(Type type, string address)
    {
        var parts = address.Split('/');
        var template = type.GetCustomAttributes<RouteAttribute>()
            .Select(r => r.Template.Split('/'))
            .First(t => t.Length == parts.Length && t.Zip(parts).All(p => p.First.StartsWith('{') || p.First == p.Second));

        return template.Zip(parts)
            .Where(p => p.First.StartsWith('{'))
            .Select(p => (p.First.Trim('{', '}', '?'), p.Second));
    }

    private static OperatorCapabilitiesDto EveryCapability()
    {
        var constructor = typeof(OperatorCapabilitiesDto).GetConstructors().Single(c => c.GetParameters().Length > 1);
        return (OperatorCapabilitiesDto)constructor.Invoke(
            constructor.GetParameters().Select(p => p.ParameterType == typeof(bool) ? (object)true : null).ToArray());
    }

    private sealed class FixedStatusHandler : HttpMessageHandler
    {
        private int _requests;

        public HttpStatusCode Status { get; set; }

        public int Requests => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent($$"""{"message":"{{ServerText}}"}""", System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }
}
