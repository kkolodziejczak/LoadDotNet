namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// Waits until a timestamp with microsecond accuracy without burning a core the whole time: sleeps most of the gap,
/// then spins the last <see cref="SpinFor"/>. Only the system clock is slept on, since only its time passes while
/// the thread sleeps; any other clock is spun on until it gets there.
/// </summary>
internal sealed class PreciseWaiter : IDisposable
{
    private static readonly TimeSpan SpinFor = TimeSpan.FromMilliseconds(1);

    private readonly TimeProvider _time;
    private readonly long _spinTicks;
    private readonly bool _sleeps;
    private readonly HighResolutionTimer? _timer;
    private readonly ManualResetEventSlim _neverSet = new();

    public PreciseWaiter(TimeProvider time)
    {
        _time = time;
        _spinTicks = Clock.Ticks(SpinFor, time);
        _sleeps = ReferenceEquals(time, TimeProvider.System);
        _timer = _sleeps ? HighResolutionTimer.TryCreate() : null;
    }

    public void WaitUntil(long timestamp)
    {
        while (true)
        {
            var remaining = timestamp - _time.GetTimestamp();
            if (remaining <= 0) return;
            if (_sleeps && remaining > _spinTicks) Sleep(TimeSpan.FromSeconds((double)(remaining - _spinTicks) / _time.TimestampFrequency));
            else Thread.SpinWait(20);
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _neverSet.Dispose();
    }

    /// <summary>
    /// Windows' default timer ticks every 15.6 ms; its high-resolution timer wakes within about 0.5 ms. Elsewhere a
    /// timed wait is already that accurate.
    /// </summary>
    private void Sleep(TimeSpan span)
    {
        if (_timer?.Sleep(span) == true) return;
        _neverSet.Wait(span);
    }
}
