using Apperture.Core.Domain.Workflow;
using Apperture.Persistence.SqlServer;
using Microsoft.EntityFrameworkCore;

namespace Apperture.RuntimePlane.Engine.Claims;

/// <summary>
/// The statements that take, renew and check a claim. Every time is the database's own, so workers whose clocks differ agree on when a
/// claim ends. Table names are the two constants below, never input.
/// </summary>
internal static class StartClaimSql
{
    public const string WorkflowTable = "WorkflowStartRequests";
    public const string OperationTable = "OperationStartRequests";

    /// <summary>Takes the row if it is free and returns the new generation, or null when it is not free.</summary>
    public static async Task<long?> TryTakeAsync(
        AppertureDbContext db, string table, string runId, string workerId, TimeSpan lease, CancellationToken cancellationToken)
    {
        // Only a workflow can be parked. A queued resume request makes a parked run claimable.
        var parked = table == WorkflowTable
            ? """
               OR (Status = {4} AND EXISTS (
                    SELECT 1 FROM WorkflowExternalControlRequests c
                    WHERE c.RunId = {0} AND c.ControlKind = {5} AND c.Status = {6}))
              """
            : "";
        var sql = $$"""
            UPDATE {{table}}
            SET Status = {2}, ClaimedBy = {1}, ClaimedAt = SYSDATETIMEOFFSET(),
                ClaimExpiresAt = DATEADD(millisecond, {3}, SYSDATETIMEOFFSET()), ClaimGeneration = ClaimGeneration + 1
            OUTPUT inserted.ClaimGeneration AS [Value]
            WHERE RunId = {0} AND (
                (Status = {7} AND ClaimedAt IS NULL)
                OR (Status = {2} AND (ClaimExpiresAt IS NULL OR ClaimExpiresAt < SYSDATETIMEOFFSET()))
               {{parked}})
            """;
        var taken = await db.Database.SqlQueryRaw<long>(
                sql,
                runId, workerId, WorkflowLifecycleStatusNames.Running, (int)lease.TotalMilliseconds,
                WorkflowLifecycleStatusNames.Parked, WorkflowExternalControlKindNames.Resume, WorkflowExternalControlStatusNames.Queued,
                WorkflowLifecycleStatusNames.Requested)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return taken.Count == 1 ? taken[0] : null;
    }

    /// <summary>
    /// Moves the end of the claim forward. False when the row has moved on to another claim or is no longer running. Inside a transaction it
    /// also keeps every other claim out until that transaction ends.
    /// </summary>
    public static async Task<bool> ExtendAsync(
        AppertureDbContext db, StartClaim claim, TimeSpan lease, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlRawAsync(
            $$"""
            UPDATE {{claim.Table}}
            SET ClaimExpiresAt = DATEADD(millisecond, {2}, SYSDATETIMEOFFSET())
            WHERE RunId = {0} AND ClaimGeneration = {1} AND Status = {3}
            """,
            [claim.RunId, claim.Generation, (int)lease.TotalMilliseconds, WorkflowLifecycleStatusNames.Running],
            cancellationToken).ConfigureAwait(false) == 1;

    /// <summary>
    /// Whether the claim still holds, keeping it that way until the current transaction ends. For a change made on another connection than
    /// the one that saves the run.
    /// </summary>
    public static async Task<bool> HoldAsync(AppertureDbContext db, StartClaim claim, CancellationToken cancellationToken)
    {
        var held = await db.Database.SqlQueryRaw<int>(
                $$"""
                SELECT 1 AS [Value] FROM {{claim.Table}} WITH (UPDLOCK, ROWLOCK)
                WHERE RunId = {0} AND ClaimGeneration = {1} AND Status = {2}
                """,
                claim.RunId, claim.Generation, WorkflowLifecycleStatusNames.Running)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return held.Count == 1;
    }

    public static async Task<byte[]?> ReadRowVersionAsync(AppertureDbContext db, StartClaim claim, CancellationToken cancellationToken)
    {
        var found = await db.Database.SqlQueryRaw<byte[]>(
                $$"""SELECT RowVersion AS [Value] FROM {{claim.Table}} WHERE RunId = {0}""", claim.RunId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return found.Count == 1 ? found[0] : null;
    }
}
