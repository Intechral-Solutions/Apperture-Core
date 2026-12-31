using System.Diagnostics;
using Apperture.Core.Application.PlatformEvents;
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
    Interrupted,

    /// <summary>The handler was told to stop at its time limit, and did not finish.</summary>
    TimedOut,

    /// <summary>The handler was told to stop because a cancel was asked for, and did not finish.</summary>
    Cancelled
}

/// <param name="StillRunning">The handler ignored the signal to stop, and was left behind.</param>
internal sealed record StepRun(StepEnd End, object? Result, Exception? Error, StepEventBuffer Events, bool StillRunning = false);

/// <summary>
/// The claims one worker holds on one kind of start request, and the only way it saves anything for them. Shared by the workflow and the
/// operation processor. No transaction is open outside <see cref="SaveAsync{T}"/>, so none is open while a step runs.
/// </summary>
internal sealed class StartClaims<TRequest>
    where TRequest : class, IClaimableStartRequest
{
    private const int MaxConcurrencyAttempts = 3;
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(5);

    private readonly AppertureDbContext _db;
    private readonly string _table;
    private readonly string _workerId;
    private readonly StartRequestLeaseOptions _lease;
    private readonly StepExecutionOptions _steps;
    private readonly ILogger? _logger;
    private readonly Dictionary<string, StartClaim> _claims = new(StringComparer.Ordinal);

    public StartClaims(AppertureDbContext db, string table, string workerId, StartRequestLeaseOptions lease, StepExecutionOptions steps, ILogger? logger)
    {
        if (lease.FindProblem() is { } problem)
            throw new ArgumentException(problem, nameof(lease));
        if (steps.FindProblem() is { } stepProblem)
            throw new ArgumentException(stepProblem, nameof(steps));
        _db = db;
        _table = table;
        _workerId = workerId;
        _lease = lease;
        _steps = steps;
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
    public Task<ClaimedSave<T>> SaveAsync<T>(
        StartClaim claim, Func<TRequest, CancellationToken, Task<T>> change, CancellationToken cancellationToken) =>
        SaveAsync(claim, change, new SentSave<T>(), cancellationToken);

    private async Task<ClaimedSave<T>> SaveAsync<T>(
        StartClaim claim, Func<TRequest, CancellationToken, Task<T>> change, SentSave<T> sent, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var saved = await SaveOnceAsync(claim, change, sent, cancellationToken).ConfigureAwait(false);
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
            catch (DbUpdateException ex) when (attempt < MaxConcurrencyAttempts && StepEvents.IsKnownKeyRefusal(ex))
            {
                // Another writer saved an event with the same dedupe key in that time. The next look finds it and leaves the event out.
            }
        }
    }

    /// <summary>
    /// Saves how a step ended. When the database cannot be reached, this goes on trying for up to the length of a claim: giving up means that
    /// the step runs again. A claim that ran out in the meantime still counts, unless another worker has taken the run. A stopping worker tries
    /// once more and then leaves it.
    /// </summary>
    public async Task<ClaimedSave<T>> SaveOutcomeAsync<T>(
        StartClaim claim, Func<TRequest, CancellationToken, Task<T>> change, CancellationToken stopping)
    {
        var pause = _lease.RenewInterval < LongestPause ? _lease.RenewInterval : LongestPause;
        var began = Stopwatch.GetTimestamp();
        var sent = new SentSave<T>();
        while (true)
        {
            try
            {
                return await SaveAsync(claim, change, sent, CancellationToken.None).ConfigureAwait(false);
            }
            catch (RetryLimitExceededException ex) when (!stopping.IsCancellationRequested && Stopwatch.GetElapsedTime(began) < _lease.LeaseDuration)
            {
                _logger?.LogWarning(ex, "The outcome of a step of run {RunId} could not be saved yet. It is tried again.", claim.RunId);
                await Task.Delay(pause, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    /// <summary>
    /// Saves how a step ended when it did not complete, with the warnings and errors it raised. When the database refuses those, the end is saved
    /// without them: it must be recorded, or the step would run again, and its events are the only part the module chose.
    /// </summary>
    public async Task<ClaimedSave<T>> SaveProblemAsync<T>(
        StartClaim claim, string? stepName, StepEventBuffer? events, Func<TRequest, CancellationToken, Task<T>> change, CancellationToken stopping)
    {
        InterruptedRuns.LogDroppedEvents(_logger, claim.RunId, stepName, events);
        IReadOnlyList<PlatformEventEnvelope> problems = events?.Problems ?? [];
        try
        {
            return await SaveOutcomeAsync(claim, WithEventsAsync, stopping).ConfigureAwait(false);
        }
        catch (Exception refused) when (refused is not RetryLimitExceededException && problems.Count > 0)
        {
            _logger?.LogError(
                refused, "The events of step {StepName} were refused, so its end is saved without them. RunId={RunId}", stepName, claim.RunId);
            return await SaveOutcomeAsync(claim, change, stopping).ConfigureAwait(false);
        }

        async Task<T> WithEventsAsync(TRequest request, CancellationToken token)
        {
            await StepEvents.AddAsync(_db, problems, token).ConfigureAwait(false);
            return await change(request, token).ConfigureAwait(false);
        }
    }

    /// <summary>The last commit that was sent for a change. While its answer is unknown, the change may not be made again.</summary>
    private sealed class SentSave<T>
    {
        public byte[]? RowVersion { get; set; }

        public T Value { get; set; } = default!;
    }

    private Task<ClaimedSave<T>> SaveOnceAsync<T>(
        StartClaim claim, Func<TRequest, CancellationToken, Task<T>> change, SentSave<T> sent, CancellationToken cancellationToken)
    {
        return _db.Database.CreateExecutionStrategy().ExecuteAsync(
            claim,
            async (_, _, token) =>
            {
                // Left by an earlier call that ran out of retries before it had an answer.
                if (await CheckAsync(token).ConfigureAwait(false) is { IsSuccessful: true } earlier)
                    return earlier.Result;
                _db.ChangeTracker.Clear();
                sent.RowVersion = null;
                return _db.Database.IsRelational()
                    ? await SqlContact.InTransactionAsync(_db, commit => SaveAsync(commit, token), token).ConfigureAwait(false)
                    : await SaveAsync(null, token).ConfigureAwait(false);
            },
            // The connection can fail after the commit reached the server. Look before doing it again.
            (_, _, token) => CheckAsync(token),
            cancellationToken);

        async Task<ExecutionResult<ClaimedSave<T>>> CheckAsync(CancellationToken token)
        {
            if (sent.RowVersion is not { } version)
                return new ExecutionResult<ClaimedSave<T>>(false, default);
            _db.ChangeTracker.Clear();
            var current = await SqlContact.CheckAsync(() => StartClaimSql.ReadRowVersionAsync(_db, claim, token)).ConfigureAwait(false);
            var committed = current is not null && current.AsSpan().SequenceEqual(version);
            return new ExecutionResult<ClaimedSave<T>>(committed, committed ? new ClaimedSave<T>(true, sent.Value) : default);
        }

        async Task<ClaimedSave<T>> SaveAsync(Func<Task>? commit, CancellationToken token)
        {
            // First, so the claim is checked and every other claim kept out before anything is read.
            var sentAt = Stopwatch.GetTimestamp();
            if (commit is not null && !await StartClaimSql.ExtendAsync(_db, claim, _lease.LeaseDuration, token).ConfigureAwait(false))
                return default;

            var request = await _db.Set<TRequest>().FindAsync([claim.RunId], token).ConfigureAwait(false);
            if (request is null || request.ClaimGeneration != claim.Generation
                || !string.Equals(request.Status, WorkflowLifecycleStatusNames.Running, StringComparison.Ordinal))
                return default;

            sent.Value = await change(request, token).ConfigureAwait(false);
            await _db.SaveChangesAsync(token).ConfigureAwait(false);
            if (commit is not null)
            {
                sent.RowVersion = (byte[]?)_db.Entry(request).Property("RowVersion").CurrentValue;
                await commit().ConfigureAwait(false);
            }

            claim.Confirm(sentAt);
            return new ClaimedSave<T>(true, sent.Value);
        }
    }

    /// <summary>
    /// Runs a step while its claim is renewed. The step is told to stop when its claim ends, when it reaches its time limit, when a cancel is
    /// asked for, or some time after the worker starts to stop. A step that does not stop is left behind after a grace time: nothing it
    /// still does is saved. The handler is called exactly once: nothing here retries it.
    /// </summary>
    public async Task<StepRun> RunStepAsync(
        StartClaim claim,
        string stepName,
        TimeSpan timeLimit,
        Func<AppertureDbContext, CancellationToken, Task<bool>> isCancelRequested,
        Func<StepEventBuffer, CancellationToken, ValueTask<object?>> run,
        CancellationToken stopping)
    {
        var events = new StepEventBuffer();
        var stop = new StepStop(_logger, claim.RunId);
        using var ended = new CancellationTokenSource();
        Task<StepRun> step;
        bool stillRunning;
        var shared = _db.Database.IsRelational();
        await using (var heartbeat = new ClaimHeartbeat(shared ? NewDb : null, claim, _lease, _logger))
        await using (heartbeat.Lost.Register(() => stop.Give(StopReason.ClaimLost)))
        {
            // On the thread pool, so a handler that never yields can still be left behind.
            step = Task.Run(CallAsync, CancellationToken.None);
            var watches = Task.WhenAll(
                StopAfterAsync(timeLimit, StopReason.TimeLimit),
                StopWithWorkerAsync(),
                shared ? StopOnCancelAsync() : Task.CompletedTask);

            await Task.WhenAny(step, stop.Given).ConfigureAwait(false);
            if (!step.IsCompleted)
                await Task.WhenAny(step, Task.Delay(_steps.StopGrace, ended.Token)).ConfigureAwait(false);
            stillRunning = !step.IsCompleted;
            await ended.CancelAsync().ConfigureAwait(false);
            await watches.ConfigureAwait(false);
        }

        events.Close();
        if (!stillRunning)
            return await step.ConfigureAwait(false);

        _logger?.LogError(
            "Step {StepName} of run {RunId} was told to stop ({Reason}) and did not within {StopGrace}. The worker goes on without it.",
            stepName, claim.RunId, stop.Reason, _steps.StopGrace);
        _ = step.ContinueWith(
            x => _logger?.LogWarning("Step {StepName} of run {RunId}, which was left behind, has ended ({End}).", stepName, claim.RunId, x.Result.End),
            CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        return new StepRun(EndFor(stop.Reason), null, null, events, StillRunning: true);

        async Task<StepRun> CallAsync()
        {
            try
            {
                return new StepRun(StepEnd.Returned, await run(events, stop.Token).ConfigureAwait(false), null, events);
            }
            catch (Exception ex)
            {
                // After the signal, an exception says that the step stopped, not that it failed. That includes a failure the module declares: a
                // handler that catches everything turns the cancellation itself into one.
                return new StepRun(EndFor(stop.Reason), null, ex, events);
            }
        }

        async Task StopAfterAsync(TimeSpan time, StopReason reason)
        {
            if (await WaitAsync(time).ConfigureAwait(false))
                stop.Give(reason);
        }

        async Task StopWithWorkerAsync()
        {
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var onStopping = stopping.Register(() => asked.TrySetResult()).ConfigureAwait(false);
            await using var onEnded = ended.Token.Register(() => asked.TrySetResult()).ConfigureAwait(false);
            await asked.Task.ConfigureAwait(false);
            await StopAfterAsync(_steps.ShutdownWait, StopReason.WorkerStopping).ConfigureAwait(false);
        }

        async Task StopOnCancelAsync()
        {
            while (await WaitAsync(_steps.CancelCheckInterval).ConfigureAwait(false))
            {
                try
                {
                    await using var db = NewDb();
                    if (!await isCancelRequested(db, ended.Token).ConfigureAwait(false))
                        continue;
                    stop.Give(StopReason.Cancelled);
                    return;
                }
                catch (Exception ex) when (!ended.IsCancellationRequested)
                {
                    _logger?.LogWarning(ex, "Looking for a cancel of run {RunId} failed. It is tried again.", claim.RunId);
                }
                catch (Exception)
                {
                    return;
                }
            }
        }

        // False when the step ended first.
        async Task<bool> WaitAsync(TimeSpan time)
        {
            try
            {
                await Task.Delay(time, ended.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }

    private static StepEnd EndFor(StopReason reason) => reason switch
    {
        StopReason.None => StepEnd.Threw,
        StopReason.TimeLimit => StepEnd.TimedOut,
        StopReason.Cancelled => StepEnd.Cancelled,
        _ => StepEnd.Interrupted
    };

    /// <summary>
    /// Lets another worker continue the run at once instead of after the claim has run out. Only for a worker that is stopping and has nothing
    /// of the run still going on. When this fails, the claim runs out by itself.
    /// </summary>
    public async Task HandOverAsync(StartClaim claim)
    {
        try
        {
            await SaveAsync(
                claim,
                (request, _) =>
                {
                    // Long past by any clock.
                    request.ClaimExpiresAt = DateTimeOffset.UnixEpoch;
                    return Task.FromResult(true);
                },
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Run {RunId} could not be handed over. Another worker continues it when its claim has run out.", claim.RunId);
        }
    }

    /// <summary>Reads on a connection of its own, for a step that is running.</summary>
    public async Task<T> ReadAsync<T>(Func<AppertureDbContext, CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        await using var db = NewDb();
        return await read(db, cancellationToken).ConfigureAwait(false);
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
