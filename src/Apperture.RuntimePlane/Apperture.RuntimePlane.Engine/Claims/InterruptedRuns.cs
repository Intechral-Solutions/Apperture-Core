using Apperture.Core.Application.OperationItems;
using Apperture.Persistence.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Apperture.RuntimePlane.Engine.Claims;

internal static class InterruptedRuns
{
    public const string StepMessage =
        "The worker stopped or lost this run before the step's result was saved. The step may have done some or all of its work.";

    public static string CancelledStepMessage(bool stillRunning) => stillRunning
        ? "The run was cancelled, but the step did not stop when it was told to. It may still be working."
        : "The step was stopped because the run was cancelled. What it had already done was not undone.";

    /// <summary>
    /// Ends the item groups an interrupted step left open: the next attempt opens its own, so nothing would ever complete them. Their items and
    /// counts stay as they are.
    /// </summary>
    public static async Task CloseItemGroupsAsync(AppertureDbContext db, string runId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var open = await db.OperationGroups
            .Where(x => x.RunId == runId && x.Status == OperationGroupStatuses.Running)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var group in open)
        {
            group.Status = OperationGroupStatuses.Failed;
            group.CompletedAtUtc = now;
            group.UpdatedAtUtc = now;
        }
    }

    public static void LogDroppedEvents(ILogger? logger, string runId, string? stepName, StepEventBuffer? events)
    {
        var dropped = events is null ? 0 : events.All.Count - events.Problems.Count;
        if (dropped > 0)
        {
            logger?.LogWarning(
                "Step {StepName} of run {RunId} failed, so {Count} platform event(s) it raised as information were not saved.",
                stepName, runId, dropped);
        }
    }
}
