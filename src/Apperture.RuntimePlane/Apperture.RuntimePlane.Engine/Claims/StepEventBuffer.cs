using Apperture.Core.Application.PlatformEvents;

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
