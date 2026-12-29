using Apperture.Core.Application.PlatformEvents;
using Apperture.Persistence.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Apperture.RuntimePlane.Engine.Claims;

/// <summary>
/// The platform events a step raised. They are saved with the step's outcome, so a step cannot announce a result that is never recorded.
/// </summary>
public sealed class StepEventBuffer
{
    private readonly Lock _gate = new();
    private readonly List<PlatformEventEnvelope> _events = [];
    private bool _closed;

    internal void Add(PlatformEventEnvelope envelope)
    {
        lock (_gate)
        {
            if (_closed)
                throw new InvalidOperationException("The step has ended, so it can raise no more platform events.");
            _events.Add(envelope);
        }
    }

    internal void Close()
    {
        lock (_gate)
            _closed = true;
    }

    internal IReadOnlyList<PlatformEventEnvelope> All
    {
        get
        {
            lock (_gate)
                return [.. _events];
        }
    }

    /// <summary>What a failed step leaves behind: its warnings and errors. Anything else could announce work that did not succeed.</summary>
    internal IReadOnlyList<PlatformEventEnvelope> Problems =>
        [.. All.Where(x => x.Severity is PlatformEventSeverities.Warning or PlatformEventSeverities.Error or PlatformEventSeverities.Critical)];
}

internal static class StepEvents
{
    /// <summary>
    /// Adds a step's events to the save in progress. An event whose dedupe key is already known is left out, as when it is saved on its own.
    /// Keys are compared as SQL Server compares them: without looking at capital letters or trailing spaces.
    /// </summary>
    public static async Task AddAsync(AppertureDbContext db, IReadOnlyList<PlatformEventEnvelope> events, CancellationToken cancellationToken)
    {
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in events)
        {
            if (e.DedupeKey is { } key
                && (!added.Add($"{e.Source}\n{e.Type}\n{key.TrimEnd(' ')}")
                    || await db.PlatformEvents.AnyAsync(x => x.Source == e.Source && x.Type == e.Type && x.DedupeKey == key, cancellationToken).ConfigureAwait(false)))
                continue;
            db.PlatformEvents.Add(SqlPlatformEventStore.ToEntity(e));
        }
    }

    /// <summary>Another writer saved the same dedupe key after <see cref="AddAsync"/> looked for it. Looking again will find it.</summary>
    public static bool IsKnownKeyRefusal(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 } sql
        && sql.Message.Contains("IX_PlatformEvents_Source_Type_DedupeKey", StringComparison.Ordinal);
}
