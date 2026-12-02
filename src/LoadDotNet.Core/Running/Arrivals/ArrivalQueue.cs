using System.Collections.Concurrent;

namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// Arrivals waiting for a free worker, by due time. One writer, the pacer; any number of readers, the workers. When
/// it holds <c>capacity</c> arrivals the next one is refused: the pacer drops and counts it.
/// </summary>
internal sealed class ArrivalQueue(int capacity)
{
    private readonly ConcurrentQueue<long> _due = new();
    private readonly ConcurrentQueue<Waiter> _idle = new();
    private int _count;
    private volatile bool _completed;

    /// <summary>Pacer: queues an arrival and wakes one parked worker; false when the queue is full.</summary>
    public bool TryWrite(long due)
    {
        if (Volatile.Read(ref _count) >= capacity) return false;
        Interlocked.Increment(ref _count);
        _due.Enqueue(due);
        WakeOne();
        return true;
    }

    /// <summary>Pacer: no more arrivals. Parked workers wake, take what is left, then stop.</summary>
    public void Complete()
    {
        _completed = true;
        while (_idle.TryDequeue(out var waiter)) waiter.TrySignal();
    }

    /// <summary>Worker: takes the oldest arrival, if there is one.</summary>
    public bool TryRead(out long due)
    {
        if (!_due.TryDequeue(out due)) return false;
        Interlocked.Decrement(ref _count);
        return true;
    }

    /// <summary>Worker: true once the pacer completed and every arrival was taken.</summary>
    public bool IsDrained => _completed && _due.IsEmpty;

    /// <summary>
    /// Worker: parks an armed waiter. It then checks again, so an arrival queued just before it parked is not missed:
    /// either the pacer finds the waiter, or the waiter finds the arrival.
    /// </summary>
    public void Park(Waiter waiter)
    {
        _idle.Enqueue(waiter);
        // Stryker disable once all : guards an interleaving of the pacer and a parking worker that no test can schedule reliably.
        if (!_due.IsEmpty || _completed) waiter.TrySignal();
    }

    /// <summary>Wakes the first parked worker still waiting; stale entries, of workers that woke themselves, are skipped.</summary>
    private void WakeOne()
    {
        while (_idle.TryDequeue(out var waiter))
        {
            // Stryker disable once all : guards an interleaving of the pacer and a parking worker that no test can schedule reliably.
            if (waiter.TrySignal()) return;
        }
    }
}
