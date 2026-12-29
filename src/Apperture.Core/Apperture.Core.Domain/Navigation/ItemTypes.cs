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

    public static IReadOnlyList<string> All { get; } =
        [Integration, Connection, Schedule, Run, Application, User, Role];

    /// <summary>True for a kind in <see cref="All"/>. Comparison is exact: links are machine-written.</summary>
    public static bool IsKnown(string? type) => type is not null && All.Contains(type, StringComparer.Ordinal);
}
