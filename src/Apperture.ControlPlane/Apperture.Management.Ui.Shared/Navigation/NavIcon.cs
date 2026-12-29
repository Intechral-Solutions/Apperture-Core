namespace Apperture.Management.Ui.Shared.Navigation;

/// <summary>
/// Icons the platform uses for navigation. The registry names an icon; only the client knows how it is drawn.
/// </summary>
public enum NavIcon
{
    // Areas
    ControlCenter,
    Integrations,
    Services,
    BusinessData,
    Config,

    // Items
    Integration,
    Connection,
    Schedule,
    Run,
    Application,
    User,
    Role,
    Module,
    Component,
    Notification,
    Contact,
    Team,
    Audit,
    Panel,

    // Pages
    Overview,
    Inventory,
    Execute,
    Permissions,
    Settings,
    Security,
    Diagnostics,
    Developer,
    Collection,
    Customer,
    Account,

    // Reserved for later item kinds
    Service,
    Schema,
    Table,
    Entity,
    Operation,
    Workspace,
}
