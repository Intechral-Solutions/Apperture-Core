using System.Diagnostics;
using Apperture.Core.Domain.Workflow;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Apperture.RuntimePlane.Engine.Claims;

/// <summary>The value of a save, or <see cref="Held"/> false when the claim was gone and nothing was saved.</summary>
internal readonly record struct ClaimedSave<T>(bool Held, T Value);

internal enum StepEnd
{
    /// <summary>The handler returned, which means that its work is done, also when it was told to stop. A handler that stops early throws.</summary>
    Returned,

    /// <summary>The handler threw.</summary>
    Threw,

    /// <summary>The handler was told to stop, because the claim ended or the worker is stopping, and did not finish. Nothing is known about its work.</summary>
    Interrupted
}

internal sealed record StepRun(StepEnd End, object? Result, Exception? Error, StepEventBuffer Events);

/// <summary>
/// The claims one worker holds on one kind of start request, and the only way it saves anything for them. Shared by the workflow and the
/// operation processor. No transaction is open outside <see cref="SaveAsync{T}"/>, so none is open while a step runs.
/// </summary>
internal sealed class StartClaims<TRequest>
    where TRequest : class, IClaimableStartRequest
{
    private const int MaxConcurrencyAttempts = 3;

    private readonly AppertureDbContext _db;
    private readonly string _table;
    private readonly string _workerId;
    private readonly StartRequestLeaseOptions _lease;
    private readonly ILogger? _logger;
    private readonly Dictionary<string, StartClaim> _claims = new(StringComparer.Ordinal);

    public StartClaims(AppertureDbContext db, string table, string workerId, StartRequestLeaseOptions lease, ILogger? logger)
    {
        if (lease.FindProblem() is { } problem)
            throw new ArgumentException(problem, nameof(lease));
        _db = db;
        _table = table;
        _workerId = workerId;
        _lease = lease;
        _logger = logger;
    }

    public async Task<bool> TryClaimAsync(string runId, CancellationToken cancellationToken)
    {
        _claims.Remove(runId);
        var sentAt = Stopwatch.GetTimestamp();
        var generation = _db.Database.IsRelational()
            ? await StartClaimSql.TryTakeAsync(_db, _table, runId, _workerId, _lease.LeaseDuration, cancellationToken).ConfigureAwait(false)
            : await TryTakeInMemoryAsync(runId, cancellationToken).ConfigureAwait(false);
        if (generation is null)
            return false;

        _claims[runId] = new StartClaim(_table, runId, generation.Value, sentAt);
        return true;
    }

    /// <summary>The claim made by the last <see cref="TryClaimAsync"/> for the run, once. Null when this worker did not claim it.</summary>
    public StartClaim? Take(string runId)
    {
        if (_claims.Remove(runId, out var claim))
            return claim;
        _logger?.LogWarning("Run {RunId} is not claimed by this worker, so it is not processed. WorkerId={WorkerId}", runId, _workerId);
        return null;
    }

    /// <summary>
    /// Makes one short, complete change to a claimed run: checks the claim, loads the request, applies <paramref name="change"/> and commits.
    /// The change may run more than once, each time on freshly loaded rows, so it may only alter tracked rows.
    /// </summary>
    public async Task<ClaimedSave<T>> SaveAsync<T>(
        StartClaim claim, Func<TRequest, CancellationToken, Task<T>> change, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var saved = await SaveOnceAsync(claim, change, cancellationToken).ConfigureAwait(false);
                if (!saved.Held)
                {
                    _logger?.LogWarning(
                        "This worker no longer holds run {RunId}, so nothing more is saved for it here. WorkerId={WorkerId} ClaimGeneration={ClaimGeneration}",
                        claim.RunId, _workerId, claim.Generation);
                }

                return saved;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxConcurrencyAttempts)
            {
                // Something other than a worker changed one of the rows between the load and the save. Load again.
            }
        }
    }

    private Task<ClaimedSave<T>> SaveOnceAsync<T>(
        StartClaim claim, Func<TRequest, CancellationToken, Task<T>> change, CancellationToken cancellationToken)
    {
        byte[]? savedVersion = null;
        T value = default!;
        return _db.Database.CreateExecutionStrategy().ExecuteAsync(
            claim,
            (_, _, token) => SqlContact.TalkAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                savedVersion = null;
                var sentAt = Stopwatch.GetTimestamp();
                await using var tx = _db.Database.IsRelational()
                    ? await _db.Database.BeginTransactionAsync(token).ConfigureAwait(false)
                    : null;

                // First, so the claim is checked and every other claim kept out before anything is read.
                if (tx is not null && !await StartClaimSql.ExtendAsync(_db, claim, _lease.LeaseDuration, token).ConfigureAwait(false))
                    return default;

                var request = await _db.Set<TRequest>().FindAsync([claim.RunId], token).ConfigureAwait(false);
                if (request is null || request.ClaimGeneration != claim.Generation
                    || !string.Equals(request.Status, WorkflowLifecycleStatusNames.Running, StringComparison.Ordinal))
                    return default;

                value = await change(request, token).ConfigureAwait(false);
                await _db.SaveChangesAsync(token).ConfigureAwait(false);
                if (tx is not null)
                {
                    savedVersion = (byte[]?)_db.Entry(request).Property("RowVersion").CurrentValue;
                    await SqlContact.CommitAsync(tx.CommitAsync, token).ConfigureAwait(false);
                }

                claim.Confirm(sentAt);
                return new ClaimedSave<T>(true, value);
            }),
            // The connection can fail after the commit reached the server. Look before doing it again.
            (_, _, token) => SqlContact.TalkAsync(async () =>
            {
                if (savedVersion is null)
                    return new ExecutionResult<ClaimedSave<T>>(false, default);
                _db.ChangeTracker.Clear();
                var current = await StartClaimSql.ReadRowVersionAsync(_db, claim, token).ConfigureAwait(false);
                var committed = current is not null && current.AsSpan().SequenceEqual(savedVersion);
                return new ExecutionResult<ClaimedSave<T>>(committed, committed ? new ClaimedSave<T>(true, value) : default);
            }),
            cancellationToken);
    }

    /// <summary>
    /// Runs a step while its claim is renewed. The step is told to stop when the claim ends or the worker stops. The handler is called
    /// exactly once: nothing here retries it.
    /// </summary>
    public async Task<StepRun> RunStepAsync(
        StartClaim claim, Func<StepEventBuffer, CancellationToken, ValueTask<object?>> run, CancellationToken stopping)
    {
        var events = new StepEventBuffer();
        object? result = null;
        Exception? error = null;
        bool toldToStop;
        await using (var heartbeat = new ClaimHeartbeat(_db.Database.IsRelational() ? NewDb : null, claim, _lease, _logger))
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(stopping, heartbeat.Lost);
            try
            {
                result = await run(events, stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                error = ex;
            }

            toldToStop = stop.IsCancellationRequested;
        }

        events.Close();
        if (error is null)
            return new StepRun(StepEnd.Returned, result, null, events);

        // After the signal, an exception says that the step stopped, not that it failed. That includes a failure the module declares: a
        // handler that catches everything turns the cancellation itself into one.
        return new StepRun(toldToStop ? StepEnd.Interrupted : StepEnd.Threw, null, error, events);
    }

    private AppertureDbContext NewDb() =>
        new((DbContextOptions<AppertureDbContext>)_db.GetService<IDbContextOptions>());

    private async Task<long?> TryTakeInMemoryAsync(string runId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        _db.ChangeTracker.Clear();
        var request = await _db.Set<TRequest>().FindAsync([runId], cancellationToken).ConfigureAwait(false);
        var free = request?.Status switch
        {
            WorkflowLifecycleStatusNames.Requested => request.ClaimedAt is null,
            WorkflowLifecycleStatusNames.Running => request.ClaimExpiresAt is null || request.ClaimExpiresAt < now,
            WorkflowLifecycleStatusNames.Parked => _table == StartClaimSql.WorkflowTable
                && await _db.WorkflowExternalControlRequests.AnyAsync(
                    x => x.RunId == runId
                         && x.ControlKind == WorkflowExternalControlKindNames.Resume
                         && x.Status == WorkflowExternalControlStatusNames.Queued,
                    cancellationToken).ConfigureAwait(false),
            _ => false
        };
        if (request is null || !free)
            return null;

        request.Status = WorkflowLifecycleStatusNames.Running;
        request.ClaimedAt = now;
        request.ClaimedBy = _workerId;
        request.ClaimExpiresAt = now + _lease.LeaseDuration;
        request.ClaimGeneration++;
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return request.ClaimGeneration;
    }
}
