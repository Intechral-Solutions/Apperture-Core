namespace Apperture.Core.Domain.Navigation;

/// <summary>
/// Keys of the pages that code outside the client may link to. They are stable names, not addresses. The client's
/// navigation registry holds the full page list.
/// </summary>
public static class PageKeys
{
    public const string ControlCenter = "control-center";
    public const string Audit = "audit";
    public const string Runs = "runs";
    public const string Integrations = "integrations";
    public const string Schedules = "schedules";
    public const string Connections = "connections";
    public const string Roles = "governance.roles";
    public const string Authentication = "auth";
    public const string StartOperation = "execute.operation";
    public const string StartWorkflow = "execute.workflow";
}
