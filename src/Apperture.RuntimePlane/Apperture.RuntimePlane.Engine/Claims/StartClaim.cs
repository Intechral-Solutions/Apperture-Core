using System.Diagnostics;

namespace Apperture.RuntimePlane.Engine.Claims;

/// <summary>One worker's claim on one start request. <see cref="Generation"/> tells it apart from every other claim on that row.</summary>
public sealed class StartClaim
{
    private long _confirmedAt;

    internal StartClaim(string table, string runId, long generation, long confirmedAt)
    {
        Table = table;
        RunId = runId;
        Generation = generation;
        _confirmedAt = confirmedAt;
    }

    public string RunId { get; }

    public long Generation { get; }

    internal string Table { get; }

    /// <summary>
    /// Time since the last successful claim, renewal or save was sent. The database counts the lease from when it received it, which is
    /// later, so by this measure the claim never seems to last longer than it does.
    /// </summary>
    internal TimeSpan Age => Stopwatch.GetElapsedTime(Interlocked.Read(ref _confirmedAt));

    internal void Confirm(long sentAt) => Interlocked.Exchange(ref _confirmedAt, sentAt);
}

/// <summary>Another worker holds the run now, or the worker goes on without this step. Nothing the step still does may be saved.</summary>
public sealed class StartClaimLostException(string runId)
    : InvalidOperationException($"This step no longer belongs to run '{runId}', so the change was not saved.");
