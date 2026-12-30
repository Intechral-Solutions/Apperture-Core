namespace Apperture.Core.Domain.Navigation;

/// <summary>
/// The kinds of item an <see cref="ItemLink"/> can name. A kind that is also an audit target uses the audit
/// vocabulary's word, except <see cref="Run"/> (workflow and operation runs share one page) and
/// <see cref="Application"/> (stored as a resource context).
/// </summary>
public static class ItemTypes
{
    public const string Integration = "integration";
    public const string Connection = "connection";
    public const string Schedule = "schedule";
    public const string Run = "run";
    public const string Application = "application";
    public const string User = "user";
    public const string Role = "role";
    public const string Module = "module";
    public const string NotificationDefinition = "notification_definition";

    /// <summary>A runtime. Its page lists the shutdown requests made for it.</summary>
    public const string RuntimeInstance = "runtime_instance";

    /// <summary>
    /// One request to shut a runtime down. Its id is only known within its runtime, so the link's id is
    /// <see cref="ItemLink.NestedId"/> of the two.
    /// </summary>
    public const string ShutdownRequest = "shutdown_request";

    public static IReadOnlyList<string> All { get; } =
        [
            Integration, Connection, Schedule, Run, Application, User, Role, Module, NotificationDefinition,
            RuntimeInstance, ShutdownRequest,
        ];

    /// <summary>True for a kind in <see cref="All"/>. Comparison is exact: links are machine-written.</summary>
    public static bool IsKnown(string? type) => type is not null && All.Contains(type, StringComparer.Ordinal);
}
