using System.Collections.Concurrent;

namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// Arrivals waiting for a free worker, by due time. One writer, the pacer; any number of readers, the workers. When
/// it holds <c>capacity</c> arrivals the next one is refused: it was offered and is never called, so it counts as dropped.
/// </summary>
internal sealed class ArrivalQueue(int capacity)
{
    private readonly ConcurrentQueue<long> _due = new();
    private readonly ConcurrentQueue<Waiter> _idle = new();
    private int _count;
    private volatile bool _completed;

    /// <summary>Pacer: queues an arrival and wakes one parked worker; refuses it when the queue is full.</summary>
    public void Write(long due)
    {
        if (Volatile.Read(ref _count) >= capacity) return;
        Interlocked.Increment(ref _count);
        _due.Enqueue(due);
        // Stryker disable once Statement : a fence against a reordering no test can schedule.
        Interlocked.MemoryBarrier(); // the arrival is visible before we look for a parked worker (see Park)
        WakeOne();
    }

    /// <summary>Pacer: no more arrivals. Parked workers wake, take what is left, then stop.</summary>
    public void Complete()
    {
        _completed = true;
        // Without a full barrier this read of the idle queue may happen before the write above is visible, while a
        // parking worker reads _completed as false: neither sees the other, and the worker waits forever.
        // Stryker disable once Statement : a fence against a reordering no test can schedule.
        Interlocked.MemoryBarrier();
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
        // Stryker disable once Statement : a fence against a reordering no test can schedule.
        Interlocked.MemoryBarrier(); // pairs with the barriers in Write and Complete
        // Stryker disable once all : matters only when an arrival or the end comes while a worker parks; tests hit that in some runs only.
        if (!_due.IsEmpty || _completed) waiter.TrySignal();
    }

    /// <summary>Wakes the first parked worker still waiting; stale entries, of workers that woke themselves, are skipped.</summary>
    private void WakeOne()
    {
        while (_idle.TryDequeue(out var waiter))
        {
            // Stryker disable once all : waking too many workers changes only CPU use, and stale entries come from a race tests hit in some runs only.
            if (waiter.TrySignal()) return;
        }
    }
}
