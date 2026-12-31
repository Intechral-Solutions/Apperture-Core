using Apperture.ControlPlane.Dashboard;
using Apperture.Core.Application.RuntimeHealth;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Governance;
using Apperture.Core.Domain.Navigation;
using Apperture.Shared.Kernel;

namespace Apperture.ControlPlane.Security;

internal static class RuntimeHealthDashboardNavigation
{
    public static (LinkTarget Link, string Label) Resolve(RuntimeHealthSnapshot snapshot)
    {
        if (snapshot.BlockedDeferredWork.Count > 0)
            return (LinkTarget.ToPage(PageKeys.Runs, new PageLinkFilter("status", "blocked")), "Open blocked runs");

        var scheduleAttention = snapshot.ScheduleDiagnostics.Any(s =>
            string.Equals(s.ScheduleHealthStatus, ScheduleHealthStatus.Blocked, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.ScheduleHealthStatus, ScheduleHealthStatus.Degraded, StringComparison.OrdinalIgnoreCase));
        if (scheduleAttention)
            return (LinkTarget.ToPage(PageKeys.Schedules), "View schedules");

        var runIds = snapshot.Anomalies
            .Select(a => a.RunId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (runIds.Count == 1)
        {
            var id = runIds[0]!.Trim();
            return (LinkTarget.ToItem(ItemTypes.Run, id), "Open related run");
        }

        return (LinkTarget.ToPage(PageKeys.ControlCenter), "Open control center");
    }
}

public sealed class RuntimeHealthDashboardCardProvider : IDashboardCardProvider
{
    private readonly IRuntimeHealthQueryService _health;
    private readonly IPrincipalContext _principalContext;
    private readonly IAuthorizationEvaluationService _authorization;

    public RuntimeHealthDashboardCardProvider(
        IRuntimeHealthQueryService health,
        IPrincipalContext principalContext,
        IAuthorizationEvaluationService authorization)
    {
        _health = health;
        _principalContext = principalContext;
        _authorization = authorization;
    }

    public int Order => 10;

    public async ValueTask<DashboardCard?> BuildAsync(CancellationToken cancellationToken = default)
    {
        var allowed = await DashboardCardProviderAuth.HasPermissionAsync(
            _principalContext,
            _authorization,
            ActionConstants.RuntimeHealthRead,
            ResourceTypeConstants.RuntimeHealth,
            cancellationToken).ConfigureAwait(false);
        if (!allowed)
            return null;

        var snapshot = await _health.GetSnapshotAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var attention = DashboardCardAttentionConvention.FromRuntimeHealthOverallStatus(snapshot.OverallStatus);
        var (link, label) = RuntimeHealthDashboardNavigation.Resolve(snapshot);

        return new DashboardCard(
            Id: "runtime-health",
            Type: "summary",
            Title: "Runtime Health",
            Order: Order,
            NavigationLink: link,
            Attention: attention,
            Summary: snapshot.OverallStatus,
            Facts:
            [
                new DashboardCardFact("Degradation reasons", snapshot.DegradationReasons.Count.ToString()),
                new DashboardCardFact("Blocked work", snapshot.BlockedDeferredWork.Count.ToString()),
                new DashboardCardFact("Anomalies", snapshot.Anomalies.Count.ToString())
            ],
            NavigationLabel: label);
    }
}
