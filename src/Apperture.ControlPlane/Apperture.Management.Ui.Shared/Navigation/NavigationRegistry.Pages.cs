using Apperture.Core.Domain.Navigation;

namespace Apperture.Management.Ui.Shared.Navigation;

public static partial class NavigationRegistry
{
    private const string ControlCenter = SectionOwnerConstants.ControlCenter;
    private const string Integrations = SectionOwnerConstants.Integrations;
    private const string Services = SectionOwnerConstants.Services;
    private const string BusinessData = SectionOwnerConstants.BusinessData;
    private const string Config = SectionOwnerConstants.Config;

    private const string AttentionGroup = "group.attention";
    private const string SystemGroup = "group.system";
    private const string ComponentsGroup = "group.components";

    /// <summary>Areas in rail order.</summary>
    public static IReadOnlyList<string> Domains { get; } = [ControlCenter, Integrations, Services, BusinessData, Config];

    public static IReadOnlyList<NavigationGroup> Groups { get; } =
    [
        new(AttentionGroup, "Attention", NavIcon.Notification, Config, "attention.teams",
            new(50, MenuPlacement.SignedInOnly, Id: "config-attention")),
        new(SystemGroup, "System", NavIcon.Settings, Config, "platform-settings",
            new(60, MenuPlacement.SignedInOnly, Id: "config-system")),

        // No capability of its own. The menu filter drops a gated heading together with everything under it, which
        // would hide Modules from someone who can manage modules but reads neither kind of component. The heading
        // stays while any entry under it survives, and loses its link when Catalog does not.
        new(ComponentsGroup, "Components", NavIcon.Component, Config, "components",
            new(20, MenuPlacement.SignedInOnly, SystemGroup, Id: "config-components")),
    ];

    public static IReadOnlyList<NavigationPage> Pages { get; } =
    [
        // --- Control Center ---
        new("home", "/", "Control Center", NavIcon.ControlCenter)
        {
            Domain = ControlCenter, AliasOf = PageKeys.ControlCenter, HasTrail = false,
        },
        new(PageKeys.ControlCenter, ShellSectionRoutes.ControlCenterHome, "Control Center", NavIcon.ControlCenter)
        {
            Domain = ControlCenter, DomainDefaultOrder = 1, Menu = new(10, MenuPlacement.SignedInOnly),
        },
        new("dashboard", ShellSectionRoutes.DashboardHome, "Control Center", NavIcon.ControlCenter)
        {
            Domain = ControlCenter, AliasOf = PageKeys.ControlCenter,
        },
        new("execute", "/execute", "Execute", NavIcon.Execute)
        {
            Domain = ControlCenter, BreadcrumbParent = PageKeys.ControlCenter, IsAction = true,
            Menu = new(30, MenuPlacement.SignedInOnly),
        },
        new(PageKeys.StartOperation, "/operations/start", "Start operation", NavIcon.Execute)
        {
            Domain = ControlCenter, BreadcrumbParent = PageKeys.ControlCenter, IsAction = true,
            LinkFilters = ["operationDefinitionId"],
        },
        new(PageKeys.StartWorkflow, "/workflows/start", "Start workflow", NavIcon.Execute)
        {
            Domain = ControlCenter, BreadcrumbParent = PageKeys.ControlCenter, IsAction = true,
            LinkFilters = ["moduleId", "workflowId"],
        },
        new(PageKeys.Audit, "/control/audit", "Audit", NavIcon.Audit)
        {
            Domain = ControlCenter, BreadcrumbParent = PageKeys.ControlCenter,
            Menu = new(40, DomainMenuCapabilityTokens.ViewAudit),
            LinkFilters = ["runId", "scheduleId", "moduleId", "hours"],
        },
        new("runtimes.shutdown-requests", "/runtimes/{RuntimeId}/controls/shutdown/requests", "Runtime", NavIcon.Operation)
        {
            Domain = ControlCenter, BreadcrumbParent = PageKeys.ControlCenter, ItemType = ItemTypes.RuntimeInstance,
        },
        new("runtimes.shutdown-requests.detail", "/runtimes/{RuntimeId}/controls/shutdown/requests/{RequestId}", "Request", NavIcon.Operation)
        {
            Domain = ControlCenter, BreadcrumbParent = "runtimes.shutdown-requests", ItemType = ItemTypes.ShutdownRequest,
        },

        // --- Integrations ---
        new(PageKeys.Integrations, "/integrations", "Integrations", NavIcon.Integration)
        {
            Domain = Integrations, DomainDefaultOrder = 1,
            Menu = new(10, DomainMenuCapabilityTokens.ViewIntegrations, Label: "All Integrations"),
        },
        new("integrations.new", "/integrations/new", "New", NavIcon.Integration)
        {
            Domain = Integrations, BreadcrumbParent = PageKeys.Integrations, IsAction = true,
        },
        new("integrations.detail", "/integrations/{IntegrationId}", "Integration", NavIcon.Integration)
        {
            Domain = Integrations, BreadcrumbParent = PageKeys.Integrations, ItemType = ItemTypes.Integration,
        },
        new("integrations.configuration", "/integrations/{IntegrationId}/settings", "Configuration", NavIcon.Settings)
        {
            Domain = Integrations, BreadcrumbParent = "integrations.detail",
            ItemType = ItemTypes.Integration, ItemView = IntegrationUiRoutes.SectionConfiguration,
        },
        new("integrations.connections", "/integrations/{IntegrationId}/connections", "Connections", NavIcon.Connection)
        {
            Domain = Integrations, BreadcrumbParent = "integrations.detail",
            ItemType = ItemTypes.Integration, ItemView = IntegrationUiRoutes.SectionConnections,
        },
        new("integrations.schedules", "/integrations/{IntegrationId}/schedules", "Schedules", NavIcon.Schedule)
        {
            Domain = Integrations, BreadcrumbParent = "integrations.detail",
            ItemType = ItemTypes.Integration, ItemView = IntegrationUiRoutes.SectionSchedules,
        },
        new("integrations.runs", "/integrations/{IntegrationId}/runs", "Runs", NavIcon.Run)
        {
            Domain = Integrations, BreadcrumbParent = "integrations.detail",
            ItemType = ItemTypes.Integration, ItemView = IntegrationUiRoutes.SectionRuns,
        },
        new("integrations.notifications", "/integrations/{IntegrationId}/notifications", "Notifications", NavIcon.Notification)
        {
            Domain = Integrations, BreadcrumbParent = "integrations.detail",
            ItemType = ItemTypes.Integration, ItemView = IntegrationUiRoutes.SectionNotifications,
        },
        new("integrations.notifications.new", "/integrations/{IntegrationId}/notifications/definitions/new", "New definition", NavIcon.Notification)
        {
            Domain = Integrations, BreadcrumbParent = "integrations.notifications", IsAction = true,
        },
        new("integrations.schedule-diagnostics", "/integrations/{IntegrationId}/schedule-diagnostics", "Schedule diagnostics", NavIcon.Diagnostics)
        {
            Domain = Integrations, BreadcrumbParent = "integrations.detail",
            ItemType = ItemTypes.Integration, ItemView = "schedule-diagnostics",
        },
        new(PageKeys.Runs, "/runs", "Runs", NavIcon.Run)
        {
            Domain = Integrations, BreadcrumbParent = PageKeys.Integrations, DomainDefaultOrder = 2,
            Menu = new(20, MenuPlacement.SignedInOnly, Label: "All Runs"),
            LinkFilters = ["status", "integrationId", "moduleId", "correlationKey", "createdFrom"],
        },
        new("runs.detail", "/runs/{RunId}", "Run", NavIcon.Run)
        {
            Domain = Integrations, BreadcrumbParent = PageKeys.Runs, ItemType = ItemTypes.Run,
        },
        new("runs.blocked", "/control/blocked-work", "Runs", NavIcon.Run)
        {
            Domain = Integrations, BreadcrumbParent = PageKeys.Integrations, AliasOf = PageKeys.Runs,
        },
        new(PageKeys.Schedules, "/schedules", "Schedules", NavIcon.Schedule)
        {
            Domain = Integrations, BreadcrumbParent = PageKeys.Integrations, DomainDefaultOrder = 3,
            Menu = new(30, DomainMenuCapabilityTokens.ManageSchedules, Label: "All Schedules"),
        },
        new("schedules.new", "/schedules/new", "New", NavIcon.Schedule)
        {
            Domain = Integrations, BreadcrumbParent = PageKeys.Schedules, IsAction = true,
        },
        new("schedules.detail", "/schedules/{ScheduleId}", "Schedule", NavIcon.Schedule)
        {
            Domain = Integrations, BreadcrumbParent = PageKeys.Schedules, ItemType = ItemTypes.Schedule,
        },

        // --- Services ---
        new(PageKeys.Connections, "/connections", "Connections", NavIcon.Connection)
        {
            Domain = Services, DomainDefaultOrder = 1,
            Menu = new(10, DomainMenuCapabilityTokens.ViewConnections, Label: "All Connections"),
        },
        new("connections.new", "/connections/new", "New", NavIcon.Connection)
        {
            Domain = Services, BreadcrumbParent = PageKeys.Connections, IsAction = true,
        },
        new("connections.detail", "/connections/{ConnectionId}", "Connection", NavIcon.Connection)
        {
            Domain = Services, BreadcrumbParent = PageKeys.Connections, ItemType = ItemTypes.Connection,
        },

        // --- Business Data ---
        new("business-data", ShellSectionRoutes.BusinessDataHome, "Business Data", NavIcon.BusinessData)
        {
            Domain = BusinessData, DomainDefaultOrder = 1,
            Menu = new(10, MenuPlacement.SignedInOnly, Label: "Collections"),
        },
        new("customers", BusinessDataUiRoutes.Customers, "Customers", NavIcon.Customer)
        {
            Domain = BusinessData, BreadcrumbParent = "business-data",
            Menu = new(20, DomainMenuCapabilityTokens.ViewIntegrations),
        },
        new("customers.detail", "/business-data/customers/{BusinessKey}", "Customer", NavIcon.Customer)
        {
            Domain = BusinessData, BreadcrumbParent = "customers", TitledByRouteKey = true,
        },
        new("customers.activity", "/business-data/customers/{BusinessKey}/activity", "Activity", NavIcon.Customer)
        {
            Domain = BusinessData, BreadcrumbParent = "customers.detail",
        },
        new("demo.customers", "/demo/customers", "Customers", NavIcon.Customer)
        {
            Domain = BusinessData, BreadcrumbParent = "business-data", AliasOf = "customers",
        },
        new("demo.customers.detail", "/demo/customers/{BusinessKey}", "Customer", NavIcon.Customer)
        {
            Domain = BusinessData, BreadcrumbParent = "customers", AliasOf = "customers.detail", TitledByRouteKey = true,
        },
        new("demo.customers.activity", "/demo/customers/{BusinessKey}/activity", "Activity", NavIcon.Customer)
        {
            Domain = BusinessData, BreadcrumbParent = "customers.detail", AliasOf = "customers.activity",
        },

        // --- Config ---
        new("config", ShellSectionRoutes.ConfigHome, "Overview", NavIcon.Overview)
        {
            Domain = Config, IsAreaHome = true, DomainDefaultOrder = 1, Menu = new(10, MenuPlacement.SignedInOnly),
        },
        new("inventory", ShellSectionRoutes.Inventory, "Inventory", NavIcon.Inventory)
        {
            Domain = Config, BreadcrumbParent = "config", Menu = new(20, MenuPlacement.SignedInOnly),
        },
        new("applications", "/config/applications", "Applications", NavIcon.Application)
        {
            Domain = Config, BreadcrumbParent = "config", Menu = new(30, MenuPlacement.SignedInOnly),
        },
        new("applications.new", "/config/applications/new", "New", NavIcon.Application)
        {
            Domain = Config, BreadcrumbParent = "applications", IsAction = true,
        },
        new("applications.detail", "/config/applications/{Id}", "Application", NavIcon.Application)
        {
            Domain = Config, BreadcrumbParent = "applications", ItemType = ItemTypes.Application,
        },

        // --- Config: governance ---
        new("governance", "/config/governance", "Governance", NavIcon.Permissions)
        {
            Domain = Config, BreadcrumbParent = "config",
            Menu = new(40, DomainMenuCapabilityTokens.ViewGovernance),
        },
        new("governance.catalog", "/config/governance/catalog", "Permission catalog", NavIcon.Permissions)
        {
            Domain = Config, BreadcrumbParent = "governance",
            Menu = new(10, DomainMenuCapabilityTokens.ViewGovernance, "governance"),
        },
        new(PageKeys.Roles, "/config/governance/roles", "Roles", NavIcon.Role)
        {
            Domain = Config, BreadcrumbParent = "governance",
            Menu = new(20, DomainMenuCapabilityTokens.ViewGovernance, "governance"),
        },
        new("governance.roles.new", "/config/governance/roles/new", "New", NavIcon.Role)
        {
            Domain = Config, BreadcrumbParent = PageKeys.Roles, IsAction = true,
        },
        new("governance.roles.detail", "/config/governance/roles/{RoleId}", "Role", NavIcon.Role)
        {
            Domain = Config, BreadcrumbParent = PageKeys.Roles, ItemType = ItemTypes.Role,
        },
        new("governance.users", "/config/governance/users", "Users", NavIcon.User)
        {
            Domain = Config, BreadcrumbParent = "governance",
            Menu = new(30, DomainMenuCapabilityTokens.ViewGovernance, "governance"),
        },
        new("governance.users.new", "/config/governance/users/new", "New", NavIcon.User)
        {
            Domain = Config, BreadcrumbParent = "governance.users", IsAction = true,
        },
        new("governance.users.from-entra", "/config/governance/users/from-entra", "Add from Microsoft Entra", NavIcon.User)
        {
            Domain = Config, BreadcrumbParent = "governance.users", IsAction = true,
        },
        new("governance.users.requests", "/config/governance/users/requests", "Requests", NavIcon.User)
        {
            Domain = Config, BreadcrumbParent = "governance.users",
        },
        new("governance.users.detail", "/config/governance/users/{UserId}", "User", NavIcon.User)
        {
            Domain = Config, BreadcrumbParent = "governance.users", ItemType = ItemTypes.User,
        },
        new("governance.users.access", "/config/governance/users/{UserId}/role-derived-access", "Role-derived access", NavIcon.Permissions)
        {
            Domain = Config, BreadcrumbParent = "governance.users.detail",
            ItemType = ItemTypes.User, ItemView = "role-derived-access",
        },

        // Old governance addresses. They redirect; no area claims them.
        new("legacy.governance.catalog", "/governance/catalog", "Permission catalog", NavIcon.Permissions)
        {
            BreadcrumbParent = "governance", AliasOf = "governance.catalog",
        },
        new("legacy.governance.roles", "/governance/roles", "Roles", NavIcon.Role)
        {
            BreadcrumbParent = "governance", AliasOf = PageKeys.Roles,
        },
        new("legacy.governance.roles.detail", "/governance/roles/{RoleId}", "Role", NavIcon.Role)
        {
            BreadcrumbParent = PageKeys.Roles, AliasOf = "governance.roles.detail",
        },
        new("legacy.governance.users", "/governance/users", "Users", NavIcon.User)
        {
            BreadcrumbParent = "governance", AliasOf = "governance.users",
        },
        new("legacy.governance.users.detail", "/governance/users/{UserId}", "User", NavIcon.User)
        {
            BreadcrumbParent = "governance.users", AliasOf = "governance.users.detail",
        },
        new("legacy.governance.users.access", "/governance/users/{UserId}/effective-access", "Role-derived access", NavIcon.Permissions)
        {
            BreadcrumbParent = "governance.users.detail", AliasOf = "governance.users.access",
        },

        // --- Config: attention ---
        new("attention.teams", "/attention/operational-teams", "Operational teams", NavIcon.Team)
        {
            Domain = Config, BreadcrumbParent = "config", BreadcrumbHeading = AttentionGroup,
            Menu = new(10, MenuPlacement.SignedInOnly, AttentionGroup),
        },
        new("attention.teams.detail", "/attention/operational-teams/{Id}", "Team", NavIcon.Team)
        {
            Domain = Config, BreadcrumbParent = "attention.teams",
        },
        new("legacy.attention.contact-groups", "/attention/contact-groups", "Operational teams", NavIcon.Team)
        {
            Domain = Config, BreadcrumbParent = "config", AliasOf = "attention.teams",
        },
        new("legacy.attention.contact-groups.detail", "/attention/contact-groups/{Id}", "Team", NavIcon.Team)
        {
            Domain = Config, BreadcrumbParent = "attention.teams", AliasOf = "attention.teams.detail",
        },
        new("attention.routing-defaults", "/attention/routing-defaults", "Routing defaults", NavIcon.Settings)
        {
            Domain = Config, BreadcrumbParent = "config", BreadcrumbHeading = AttentionGroup,
            Menu = new(20, MenuPlacement.SignedInOnly, AttentionGroup),
        },
        new("contacts", "/config/contacts", "Managed contacts", NavIcon.Contact)
        {
            Domain = Config, BreadcrumbParent = "config", BreadcrumbHeading = AttentionGroup,
            Menu = new(30, DomainMenuCapabilityTokens.ViewManagedContacts, AttentionGroup),
        },
        new("contacts.detail", "/config/contacts/{Id?}", "Contact", NavIcon.Contact)
        {
            Domain = Config, BreadcrumbParent = "contacts",
        },

        // --- Config: notifications ---
        new("notifications", "/config/notifications", "Notifications", NavIcon.Notification)
        {
            Domain = Config, BreadcrumbParent = "config", BreadcrumbHeading = AttentionGroup,
            Menu = new(40, DomainMenuCapabilityTokens.ViewNotificationDefinitions, AttentionGroup),
        },
        new("notifications.definitions", "/config/notifications/definitions", "Definitions", NavIcon.Notification)
        {
            Domain = Config, BreadcrumbParent = "notifications",
            Menu = new(10, DomainMenuCapabilityTokens.ViewNotificationDefinitions, "notifications"),
        },
        new("notifications.definitions.new", "/config/notifications/definitions/new", "New", NavIcon.Notification)
        {
            Domain = Config, BreadcrumbParent = "notifications.definitions", IsAction = true,
        },
        new("notifications.definitions.detail", "/config/notifications/definitions/{DefinitionId}", "Definition", NavIcon.Notification)
        {
            Domain = Config, BreadcrumbParent = "notifications.definitions", ItemType = ItemTypes.NotificationDefinition,
        },
        new("notifications.definitions.edit", "/config/notifications/definitions/{DefinitionId}/edit", "Edit", NavIcon.Notification)
        {
            Domain = Config, BreadcrumbParent = "notifications.definitions.detail", IsAction = true,
        },
        new("notifications.instances", "/config/notifications/instances", "Instances", NavIcon.Notification)
        {
            Domain = Config, BreadcrumbParent = "notifications",
            Menu = new(20, DomainMenuCapabilityTokens.ViewNotificationDefinitions, "notifications"),
        },
        new("notifications.instances.detail", "/config/notifications/instances/{InstanceId}", "Instance", NavIcon.Notification)
        {
            Domain = Config, BreadcrumbParent = "notifications.instances",
        },
        new("notifications.delivery", "/config/notifications/delivery", "Delivery", NavIcon.Notification)
        {
            Domain = Config, BreadcrumbParent = "notifications",
            Menu = new(30, DomainMenuCapabilityTokens.ViewNotificationDefinitions, "notifications"),
        },
        new("notifications.diagnostics", "/config/notifications/diagnostics", "Diagnostics", NavIcon.Diagnostics)
        {
            Domain = Config, BreadcrumbParent = "notifications",
            Menu = new(40, DomainMenuCapabilityTokens.ViewNotificationDefinitions, "notifications"),
        },

        // --- Config: system ---
        new("platform-settings", "/config/platform-settings", "Platform settings", NavIcon.Settings)
        {
            Domain = Config, BreadcrumbParent = "config",
            Menu = new(10, DomainMenuCapabilityTokens.ViewPlatformSettings, SystemGroup),
        },
        new("components", "/components", "Components", NavIcon.Component)
        {
            Domain = Config, BreadcrumbParent = "config",
            Menu = new(10, DomainMenuCapabilityTokens.ViewComponents, ComponentsGroup, Label: "Catalog"),
        },
        new("components.detail", "/components/{Kind}/{NativeId}", "Component", NavIcon.Component)
        {
            Domain = Config, BreadcrumbParent = "components",
        },
        new("modules", "/modules", "Modules", NavIcon.Module)
        {
            Domain = Config, BreadcrumbParent = "config",
            Menu = new(20, DomainMenuCapabilityTokens.ManageModules, ComponentsGroup),
        },
        new("modules.detail", "/modules/{ModuleId}", "Module", NavIcon.Module)
        {
            Domain = Config, BreadcrumbParent = "modules", ItemType = ItemTypes.Module,
        },
        new(PageKeys.Authentication, "/config/auth", "Auth", NavIcon.Security)
        {
            Domain = Config, BreadcrumbParent = "config",
            Menu = new(30, DomainMenuCapabilityTokens.ViewAuthConfiguration, SystemGroup, Label: "Authentication"),
        },
        new("auth.sign-in", "/config/auth/sign-in", "Sign-in experience", NavIcon.Security)
        {
            Domain = Config, BreadcrumbParent = PageKeys.Authentication,
            Menu = new(10, DomainMenuCapabilityTokens.ViewAuthConfiguration, PageKeys.Authentication),
        },
        new("legacy.security.sign-in", "/config/security/sign-in", "Sign-in experience", NavIcon.Security)
        {
            Domain = Config, BreadcrumbParent = PageKeys.Authentication, AliasOf = "auth.sign-in",
        },
        new("auth.tenants", "/config/auth/tenants", "Entra tenants", NavIcon.Security)
        {
            Domain = Config, BreadcrumbParent = PageKeys.Authentication,
            Menu = new(20, DomainMenuCapabilityTokens.ViewAuthConfiguration, PageKeys.Authentication),
        },
        new("auth.entra.users", "/config/auth/entra/{RegistrationId}/users", "Directory users", NavIcon.User)
        {
            Domain = Config, BreadcrumbParent = "auth.tenants",
        },
        new("auth.entra.groups", "/config/auth/entra/{RegistrationId}/groups", "Directory groups", NavIcon.Team)
        {
            Domain = Config, BreadcrumbParent = "auth.tenants",
        },
        new("developer", ShellSectionRoutes.DeveloperTasks, "Developer & internal", NavIcon.Developer)
        {
            Domain = Config, BreadcrumbParent = "config",
            Menu = new(40, MenuPlacement.SignedInOnly, SystemGroup, Id: "config-developer"),
        },
        new("dashboard.layout", "/dashboard/layout", "Edit layout", NavIcon.Developer)
        {
            Domain = Config, BreadcrumbParent = "developer",
        },
        new("dashboard.add", "/dashboard/add", "Add page", NavIcon.Developer)
        {
            Domain = Config, BreadcrumbParent = "developer",
        },
        new("dashboard.manage", "/dashboard/manage", "Manage", NavIcon.Developer)
        {
            Domain = Config, BreadcrumbParent = "developer",
        },
        new("dashboard.delete", "/dashboard/delete", "Delete page", NavIcon.Developer)
        {
            Domain = Config, BreadcrumbParent = "developer",
        },

        // --- The person's own pages: outside every area ---
        new("account", AccountUiRoutes.Root, "Account", NavIcon.Account),
        new("account.security", "/account/security", "Account", NavIcon.Security) { AliasOf = "account" },
        new("account.profile", "/account/profile", "Profile", NavIcon.Account) { BreadcrumbParent = "account" },
        new("account.notifications", "/account/notifications", "Notifications", NavIcon.Notification) { BreadcrumbParent = "account" },
        new("account.preferences", "/account/preferences", "Appearance & regional", NavIcon.Settings) { BreadcrumbParent = "account" },
        new("legacy.preferences", "/preferences", "Appearance & regional", NavIcon.Settings)
        {
            BreadcrumbParent = "account", AliasOf = "account.preferences",
        },
        new("account.verify-email", "/account/verify-email", "Verify contact email", NavIcon.Security),
        new("account.setup-password", "/account/setup-password", "Set up password", NavIcon.Security),
        new("account.reset-password", "/account/reset-password", "Reset password", NavIcon.Security),
        new("account.forgot-password", "/account/forgot-password", "Forgot password", NavIcon.Security),
        new("my-notifications", "/me/notifications", "My notifications", NavIcon.Notification),

        // Where ItemOpenPath leads. It only forwards to the item's page.
        new("open", "/open/{Type}/{Id}/{View?}", "Open", NavIcon.Notification) { HasTrail = false },

        // --- Before sign-in, and the internal nested-menu sample ---
        new("login", "/login", "Sign in", NavIcon.Security) { HasTrail = false },
        new("login.local", "/login/local", "Sign in", NavIcon.Security) { HasTrail = false },
        new("access-request", "/access-request", "Request access", NavIcon.Security),
        new("demo.nested-nav", "/demo/nested-nav", "Nested navigation", NavIcon.Developer) { HasTrail = false },
        new("demo.nested-nav.item", "/demo/nested-nav/{*Slugs}", "Nested navigation", NavIcon.Developer)
        {
            BreadcrumbParent = "demo.nested-nav", HasTrail = false,
        },
    ];
}
