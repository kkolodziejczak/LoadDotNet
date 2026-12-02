using System.Threading.Tasks.Sources;

namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// A worker parked until an arrival or the end comes. Armed before it parks, signalled at most once per arming: a
/// signal to a waiter that already woke (it found an arrival itself) is refused, so the next one gets it.
/// </summary>
internal abstract class Waiter
{
    private int _armed;

    /// <summary>Wakes the waiter if it is armed; false when it was not.</summary>
    public bool TrySignal()
    {
        if (Interlocked.Exchange(ref _armed, 0) != 1) return false;
        Wake();
        return true;
    }

    protected void Arm() => Volatile.Write(ref _armed, 1);

    protected abstract void Wake();
}

/// <summary>Parks a sync worker's thread; reusable, nothing to dispose.</summary>
internal sealed class BlockingWaiter : Waiter
{
    private readonly object _lock = new(); // not System.Threading.Lock: Monitor.Wait and Pulse need a monitor
    private bool _woken;

    public void Prepare()
    {
        lock (_lock) _woken = false;
        Arm();
    }

    public void Block()
    {
        lock (_lock)
        {
            while (!_woken) Monitor.Wait(_lock);
        }
    }

    protected override void Wake()
    {
        lock (_lock)
        {
            _woken = true;
            Monitor.Pulse(_lock);
        }
    }
}

/// <summary>Parks an async worker without a thread and without a new task per wait.</summary>
internal sealed class AwaitableWaiter : Waiter, IValueTaskSource
{
    private ManualResetValueTaskSourceCore<bool> _core = new() { RunContinuationsAsynchronously = true };

    public ValueTask Prepare()
    {
        _core.Reset();
        Arm();
        return new ValueTask(this, _core.Version);
    }

    protected override void Wake() => _core.SetResult(true);

    void IValueTaskSource.GetResult(short token) => _core.GetResult(token);

    ValueTaskSourceStatus IValueTaskSource.GetStatus(short token) => _core.GetStatus(token);

    void IValueTaskSource.OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
        _core.OnCompleted(continuation, state, token, flags);
}
