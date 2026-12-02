namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>What a worker does next.</summary>
internal enum Arrival
{
    /// <summary>A call is due now: make it. <see cref="ArrivalCursor.Due"/> says when it was due.</summary>
    Due,

    /// <summary>No call yet: wait, then ask again.</summary>
    NotYet,

    /// <summary>No more calls: the worker is done.</summary>
    NoMore,
}

/// <summary>
/// One worker's view of its calls. Asking never blocks; waiting is a separate step, so an async worker awaits a
/// reusable waiter instead of a new task per call.
/// </summary>
internal abstract class ArrivalCursor
{
    /// <summary>When the current call was due, in clock ticks: latency is measured from here.</summary>
    public long Due { get; protected set; }

    /// <summary>Whether a call is due now; sets <see cref="Due"/> when one is.</summary>
    public abstract Arrival Next(Window window, CancellationToken cancellationToken);

    /// <summary>Sync worker: blocks until the next call may be due.</summary>
    public abstract void Wait(Window window, CancellationToken cancellationToken);

    /// <summary>Async worker: completes when the next call may be due.</summary>
    public abstract ValueTask WaitAsync(Window window, CancellationToken cancellationToken);
}
