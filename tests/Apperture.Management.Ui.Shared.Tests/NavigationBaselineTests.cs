using System.Text;
using Apperture.Management.Ui.Shared.Models;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Shared.Tests;

/// <summary>
/// The whole menu, the area of every address and the static titles, written out. Update an expectation here only when
/// the product owner has approved the visible change.
/// </summary>
public sealed class NavigationBaselineTests
{
    private const string FullMenu = """
        Control Center
          Control Center | /control/center
          Execute | /execute
          Audit | /control/audit | ViewAudit
        Integrations
          All Integrations | /integrations | ViewIntegrations
          All Runs | /runs
          All Schedules | /schedules | ManageSchedules
        Services
          All Connections | /connections | ViewConnections
        Business Data
          Collections | /business-data
          Customers | /business-data/customers | ViewIntegrations
        Config
          Overview | /config
          Inventory | /config/inventory
          Applications | /config/applications
          Governance | /config/governance | ViewGovernance
            Permission catalog | /config/governance/catalog | ViewGovernance
            Roles | /config/governance/roles | ViewGovernance
            Users | /config/governance/users | ViewGovernance
          Attention | /attention/operational-teams | #config-attention
            Operational teams | /attention/operational-teams
            Routing defaults | /attention/routing-defaults
            Managed contacts | /config/contacts | ViewManagedContacts
            Notifications | /config/notifications | ViewNotificationDefinitions
              Definitions | /config/notifications/definitions | ViewNotificationDefinitions
              Instances | /config/notifications/instances | ViewNotificationDefinitions
              Delivery | /config/notifications/delivery | ViewNotificationDefinitions
              Diagnostics | /config/notifications/diagnostics | ViewNotificationDefinitions
          System | /config/platform-settings | #config-system
            Platform settings | /config/platform-settings | ViewPlatformSettings
            Components | /components | #config-components
              Catalog | /components | ViewComponents
              Modules | /modules | ManageModules
            Authentication | /config/auth | ViewAuthConfiguration
              Sign-in experience | /config/auth/sign-in | ViewAuthConfiguration
              Entra tenants | /config/auth/tenants | ViewAuthConfiguration
            Developer & internal | /config/developer | #config-developer
        """;

    /// <summary>Every token there is, used by an entry or not. Every combination of them is compared.</summary>
    private static readonly string[] Tokens = typeof(DomainMenuCapabilityTokens).GetFields()
        .Where(f => f.IsLiteral)
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToArray();

    [Fact]
    public void Menu_is_as_approved_for_every_combination_of_capabilities()
    {
        for (var mask = 0; mask < 1 << Tokens.Length; mask++)
        {
            var held = Tokens.Where((_, i) => (mask & (1 << i)) != 0).ToHashSet(StringComparer.Ordinal);

            var actual = Render(DomainMenuCapabilityFilter.Apply(ControlPanelMenuDefinitions.GetDefaultMenus(), held.Contains));
            var expected = Render(DomainMenuCapabilityFilter.Apply(Parse(FullMenu), held.Contains));

            actual.Should().Be(expected, "the menu must match for [{0}]", string.Join(", ", held));
        }
    }

    [Theory]
    [InlineData("Control Center",
        "/ /control/center /control/audit /dashboard /execute /operations/start "
        + "/workflows/start /runtimes/rt1/controls/shutdown/requests /runtimes/rt1/controls/shutdown/requests/q1")]
    [InlineData("Integrations",
        "/integrations /integrations/new /integrations/i1 /integrations/i1/settings /integrations/i1/connections "
        + "/integrations/i1/schedules /integrations/i1/runs /integrations/i1/notifications "
        + "/integrations/i1/notifications/definitions/new /integrations/i1/schedule-diagnostics "
        + "/runs /runs/r1 /control/blocked-work /schedules /schedules/new /schedules/s1")]
    [InlineData("Services", "/connections /connections/new /connections/c1")]
    [InlineData("Business Data",
        "/business-data /business-data/customers /business-data/customers/acme /business-data/customers/acme/activity "
        + "/demo/customers /demo/customers/acme /demo/customers/acme/activity")]
    [InlineData("Config",
        "/config /config/inventory "
        + "/config/applications /config/applications/new /config/applications/a1 /config/governance "
        + "/config/governance/catalog /config/governance/roles /config/governance/roles/new /config/governance/roles/r1 "
        + "/config/governance/users /config/governance/users/new /config/governance/users/from-entra "
        + "/config/governance/users/requests /config/governance/users/u1 /config/governance/users/u1/role-derived-access "
        + "/attention/operational-teams /attention/operational-teams/t1 /attention/contact-groups /attention/contact-groups/t1 "
        + "/attention/routing-defaults /config/contacts /config/contacts/c1 /config/notifications "
        + "/config/notifications/definitions /config/notifications/definitions/new /config/notifications/definitions/d1 "
        + "/config/notifications/definitions/d1/edit /config/notifications/instances /config/notifications/instances/i1 "
        + "/config/notifications/delivery /config/notifications/diagnostics /config/platform-settings /components "
        + "/components/connector/Some.Component /modules /modules/Some.Module /config/auth /config/auth/sign-in "
        + "/config/security/sign-in /config/auth/tenants /config/auth/entra/e1/users /config/auth/entra/e1/groups "
        + "/config/developer /dashboard/layout /dashboard/add /dashboard/manage /dashboard/delete")]
    [InlineData("",
        "/governance/catalog /governance/roles /governance/roles/r1 /governance/users /governance/users/u1 "
        + "/governance/users/u1/effective-access /account /account/security /account/profile /account/notifications "
        + "/account/preferences /preferences /account/verify-email /account/setup-password /account/reset-password "
        + "/account/forgot-password /me/notifications /open/run/r1 /open/integration/i1/runs /login /login/local /access-request /demo/nested-nav /demo/nested-nav/a/b "
        + "/configuration /not-a-page")]
    public void Active_area_is_as_approved(string area, string paths)
    {
        var menus = ControlPanelMenuDefinitions.GetDefaultMenus();
        foreach (var path in paths.Split(' '))
        {
            RouteToSectionResolver.Resolve(path, menus.GetValueOrDefault, menus.Keys).Should().Be(area, path);
            RouteToSectionResolver.Resolve(path + "/", menus.GetValueOrDefault, menus.Keys).Should().Be(area, path + "/");
        }
    }

    [Theory]
    [InlineData("/control/center", "Control Center")]
    [InlineData("/dashboard", "Control Center")]
    [InlineData("/runs", "Runs")]
    [InlineData("/runs/r1", "Run")]
    [InlineData("/control/blocked-work", "Runs")]
    [InlineData("/execute", "Execute")]
    [InlineData("/operations/start", "Start operation")]
    [InlineData("/workflows/start", "Start workflow")]
    [InlineData("/control/audit", "Audit")]
    [InlineData("/runtimes/rt1/controls/shutdown/requests", "Runtime")]
    [InlineData("/runtimes/rt1/controls/shutdown/requests/q1", "Request")]
    [InlineData("/integrations", "Integrations")]
    [InlineData("/integrations/new", "New")]
    [InlineData("/integrations/i1", "Integration")]
    [InlineData("/integrations/i1/settings", "Configuration")]
    [InlineData("/integrations/i1/connections", "Connections")]
    [InlineData("/integrations/i1/schedules", "Schedules")]
    [InlineData("/integrations/i1/runs", "Runs")]
    [InlineData("/integrations/i1/notifications", "Notifications")]
    [InlineData("/integrations/i1/notifications/definitions/new", "New definition")]
    [InlineData("/integrations/i1/schedule-diagnostics", "Schedule diagnostics")]
    [InlineData("/business-data", "Business Data")]
    [InlineData("/business-data/customers", "Customers")]
    [InlineData("/business-data/customers/acme", "acme")]
    [InlineData("/business-data/customers/acme/activity", "Activity")]
    [InlineData("/demo/customers/acme", "acme")]
    [InlineData("/connections", "Connections")]
    [InlineData("/connections/new", "New")]
    [InlineData("/connections/c1", "Connection")]
    [InlineData("/schedules", "Schedules")]
    [InlineData("/schedules/new", "New")]
    [InlineData("/schedules/s1", "Schedule")]
    [InlineData("/config", "Overview")]
    [InlineData("/config/inventory", "Inventory")]
    [InlineData("/config/applications/a1", "Application")]
    [InlineData("/config/governance", "Governance")]
    [InlineData("/config/governance/catalog", "Permission catalog")]
    [InlineData("/config/governance/roles/r1", "Role")]
    [InlineData("/config/governance/users/from-entra", "Add from Microsoft Entra")]
    [InlineData("/config/governance/users/requests", "Requests")]
    [InlineData("/config/governance/users/u1", "User")]
    [InlineData("/config/governance/users/u1/role-derived-access", "Role-derived access")]
    [InlineData("/governance/users/u1/effective-access", "Role-derived access")]
    [InlineData("/attention/operational-teams", "Operational teams")]
    [InlineData("/attention/contact-groups/t1", "Team")]
    [InlineData("/attention/routing-defaults", "Routing defaults")]
    [InlineData("/config/contacts", "Managed contacts")]
    [InlineData("/config/contacts/c1", "Contact")]
    [InlineData("/config/notifications", "Notifications")]
    [InlineData("/config/notifications/definitions/d1", "Definition")]
    [InlineData("/config/notifications/definitions/d1/edit", "Edit")]
    [InlineData("/config/notifications/instances/i1", "Instance")]
    [InlineData("/config/notifications/delivery", "Delivery")]
    [InlineData("/config/notifications/diagnostics", "Diagnostics")]
    [InlineData("/components", "Components")]
    [InlineData("/components/connector/Some.Component", "Component")]
    [InlineData("/modules/Some.Module", "Module")]
    [InlineData("/config/auth", "Auth")]
    [InlineData("/config/security/sign-in", "Sign-in experience")]
    [InlineData("/config/auth/tenants", "Entra tenants")]
    [InlineData("/config/auth/entra/e1/users", "Directory users")]
    [InlineData("/config/auth/entra/e1/groups", "Directory groups")]
    [InlineData("/dashboard/layout", "Edit layout")]
    [InlineData("/dashboard/add", "Add page")]
    [InlineData("/dashboard/manage", "Manage")]
    [InlineData("/dashboard/delete", "Delete page")]
    [InlineData("/account", "Account")]
    [InlineData("/account/security", "Account")]
    [InlineData("/account/profile", "Profile")]
    [InlineData("/account/notifications", "Notifications")]
    [InlineData("/preferences", "Appearance & regional")]
    [InlineData("/account/verify-email", "Verify contact email")]
    [InlineData("/account/setup-password", "Set up password")]
    [InlineData("/account/reset-password", "Reset password")]
    [InlineData("/account/forgot-password", "Forgot password")]
    [InlineData("/me/notifications", "My notifications")]
    [InlineData("/open/run/r1", "Open")]
    [InlineData("/login", null)]
    [InlineData("/demo/nested-nav/a", null)]
    [InlineData("/not-a-page", null)]
    public void Static_title_is_as_approved(string path, string? title)
    {
        ManagementBreadcrumbResolver.ResolveOrientation(path).Title.Should().Be(title);
    }

    private static Dictionary<string, DomainMenu> Parse(string outline)
    {
        var menus = new Dictionary<string, DomainMenu>(StringComparer.OrdinalIgnoreCase);
        var levels = new List<List<DomainMenuItem>>();
        foreach (var line in outline.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var depth = (line.Length - line.TrimStart().Length) / 2;
            var fields = line.Trim().Split(" | ");
            if (depth == 0)
            {
                var menu = new DomainMenu();
                menus[fields[0]] = menu;
                levels = [menu.Items];
                continue;
            }

            var item = new DomainMenuItem
            {
                Text = fields[0],
                Href = fields[1],
                Id = fields.Skip(2).FirstOrDefault(f => f.StartsWith('#'))?[1..],
                RequiredCapability = fields.Skip(2).FirstOrDefault(f => !f.StartsWith('#')),
                Children = [],
            };
            levels[depth - 1].Add(item);
            levels.RemoveRange(depth, levels.Count - depth);
            levels.Add(item.Children);
        }

        return menus;
    }

    private static string Render(Dictionary<string, DomainMenu> menus)
    {
        var text = new StringBuilder();
        foreach (var (name, menu) in menus)
        {
            text.Append(name).Append('\n');
            Append(menu.Items, 1);
        }

        return text.ToString();

        void Append(IEnumerable<DomainMenuItem>? items, int depth)
        {
            foreach (var item in items ?? [])
            {
                text.Append(' ', depth * 2).Append(item.Text).Append(" | ").Append(item.Href).Append(" | ").Append(item.Id).Append('\n');
                Append(item.Children, depth + 1);
            }
        }
    }
}
