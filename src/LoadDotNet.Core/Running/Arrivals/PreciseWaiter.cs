namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// Waits until a timestamp with microsecond accuracy without burning a core the whole time: sleeps most of the gap,
/// then spins the last <see cref="SpinFor"/>. Only the system clock is slept on, since only its time passes while
/// the thread sleeps; any other clock is spun on until it gets there.
/// </summary>
internal sealed class PreciseWaiter : IDisposable
{
    private static readonly TimeSpan SpinFor = TimeSpan.FromMilliseconds(1);

    /// <summary>The longest single sleep, so a cancellation is seen within it.</summary>
    private static readonly TimeSpan SleepAtMost = TimeSpan.FromMilliseconds(50);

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
        // Stryker disable once all : the Windows timer is created only for the real system clock, which unit tests replace.
        _timer = _sleeps ? HighResolutionTimer.TryCreate() : null;
    }

    /// <summary>Waits until <paramref name="timestamp"/>; false when cancelled first.</summary>
    public bool WaitUntil(long timestamp, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var remaining = timestamp - _time.GetTimestamp();
            // Stryker disable once Equality : differs by one clock tick.
            if (remaining <= 0) return true;
            // Stryker disable once all : whether to sleep or spin, and for how long, changes CPU use, not when the wait ends.
            if (_sleeps && remaining > _spinTicks) Sleep(Shorter(TimeSpan.FromSeconds((double)(remaining - _spinTicks) / _time.TimestampFrequency), SleepAtMost));
            else Thread.SpinWait(20);
        }
        return false;
    }

    // Stryker disable once all : used only for real sleeps, see Sleep.
    private static TimeSpan Shorter(TimeSpan first, TimeSpan second) => first < second ? first : second;

    // Stryker disable all : releasing the timer and event handles is not observable from a test.
    public void Dispose()
    {
        _timer?.Dispose();
        _neverSet.Dispose();
    }
    // Stryker restore all

    // Stryker disable all : sleeps happen only on the real system clock, which unit tests replace; sleeping less or more changes CPU use, not results. The BenchmarkDotNet integration tests run it.
    /// <summary>
    /// Windows' default timer ticks every 15.6 ms; its high-resolution timer wakes within about 0.5 ms. Elsewhere a
    /// timed wait is already that accurate.
    /// </summary>
    private void Sleep(TimeSpan span)
    {
        if (_timer?.Sleep(span) == true) return;
        _neverSet.Wait(span);
    }
    // Stryker restore all
}
