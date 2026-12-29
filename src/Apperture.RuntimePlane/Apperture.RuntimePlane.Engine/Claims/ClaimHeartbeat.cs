using System.Diagnostics;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Microsoft.Extensions.Logging;

namespace Apperture.RuntimePlane.Engine.Claims;

/// <summary>
/// Renews a claim on a connection of its own while a step runs. When another worker has taken the run, or renewal has failed for so long that
/// one soon could, <see cref="Lost"/> is signalled so the step can stop first.
/// </summary>
internal sealed class ClaimHeartbeat : IAsyncDisposable
{
    private readonly Func<AppertureDbContext> _newDb;
    private readonly StartClaim _claim;
    private readonly StartRequestLeaseOptions _lease;
    private readonly ILogger? _logger;
    private readonly CancellationTokenSource _lost = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    /// <param name="newDb">Opens a context on its own connection, or null when the store cannot be shared with another worker (tests).</param>
    public ClaimHeartbeat(Func<AppertureDbContext>? newDb, StartClaim claim, StartRequestLeaseOptions lease, ILogger? logger)
    {
        _claim = claim;
        _lease = lease;
        _logger = logger;
        _newDb = newDb ?? (() => throw new InvalidOperationException("No database to renew the claim in."));
        // On the thread pool, so a step that never yields cannot keep its own claim from being renewed.
        _loop = newDb is null ? Task.CompletedTask : Task.Run(RenewAsync);
    }

    public CancellationToken Lost => _lost.Token;

    private async Task RenewAsync()
    {
        var giveUpAt = _lease.LeaseDuration - _lease.RenewInterval;
        var retryDelay = TimeSpan.FromTicks(Math.Min(_lease.RenewInterval.Ticks / 4, TimeSpan.FromSeconds(5).Ticks));
        var delay = _lease.RenewInterval;
        try
        {
            while (true)
            {
                var left = giveUpAt - _claim.Age;
                if (left <= TimeSpan.Zero)
                {
                    _logger?.LogError("The claim on run {RunId} could not be renewed in time. Its step is told to stop.", _claim.RunId);
                    await _lost.CancelAsync().ConfigureAwait(false);
                    return;
                }

                await Task.Delay(delay < left ? delay : left, _stop.Token).ConfigureAwait(false);

                try
                {
                    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                    var time = giveUpAt - _claim.Age;
                    attempt.CancelAfter(time > retryDelay ? time : retryDelay);
                    var sentAt = Stopwatch.GetTimestamp();
                    await using var db = _newDb();
                    if (!await StartClaimSql.ExtendAsync(db, _claim, _lease.LeaseDuration, attempt.Token).ConfigureAwait(false))
                    {
                        _logger?.LogWarning("Another worker has taken run {RunId}. The step running here is told to stop.", _claim.RunId);
                        await _lost.CancelAsync().ConfigureAwait(false);
                        return;
                    }

                    _claim.Confirm(sentAt);
                    delay = _lease.RenewInterval;
                }
                catch (Exception ex) when (!_stop.IsCancellationRequested)
                {
                    _logger?.LogWarning(ex, "Renewing the claim on run {RunId} failed. It is tried again.", _claim.RunId);
                    delay = retryDelay;
                }
            }
        }
        catch (Exception) when (_stop.IsCancellationRequested)
        {
            // The step has ended.
        }
        catch (Exception ex)
        {
            // Only a step's own cancellation callback can throw here. The signal was given; the step decides what it does with it.
            _logger?.LogWarning(ex, "The step of run {RunId} failed while it was told to stop.", _claim.RunId);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        _stop.Dispose();
        _lost.Dispose();
    }
}
