using Microsoft.Extensions.Logging;

namespace Apperture.RuntimePlane.Engine.Claims;

internal enum StopReason
{
    None,
    ClaimLost,
    TimeLimit,
    Cancelled,
    WorkerStopping
}

/// <summary>The one signal that tells a step to stop, and why. The first reason counts.</summary>
internal sealed class StepStop(ILogger? logger, string runId)
{
    // Never disposed: a step that ignores the signal can go on using the token.
    private readonly CancellationTokenSource _signal = new();
    private readonly TaskCompletionSource _given = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _reason;

    public CancellationToken Token => _signal.Token;

    /// <summary>Completes when the signal is given.</summary>
    public Task Given => _given.Task;

    public StopReason Reason => (StopReason)Volatile.Read(ref _reason);

    public void Give(StopReason reason)
    {
        if (Interlocked.CompareExchange(ref _reason, (int)reason, (int)StopReason.None) != (int)StopReason.None)
            return;
        _given.TrySetResult();
        // Not awaited, and not on this thread: what a step does when it is told to stop can block or throw.
        _ = Task.Run(async () =>
        {
            try
            {
                await _signal.CancelAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The step of run {RunId} failed while it was told to stop.", runId);
            }
        });
    }
}
