namespace LoadDotNet.Core.Tests.TestDoubles;

/// <summary>
/// A clock that only moves when a test moves it, typically from inside the workload ("this call takes 100 µs").
/// Ticks are nanoseconds unless the test picks another rate. Like a real clock it does not start at zero.
/// Timers stay real, so drain timeouts still end.
/// </summary>
internal sealed class ManualTime(long ticksPerSecond = 1_000_000_000) : TimeProvider
{
    private long _now = 1_000_000_000_000;
    private long _reads;
    private long _failingRead = -1;

    public override long TimestampFrequency => ticksPerSecond;

    /// <summary>A clock whose read after <paramref name="reads"/> successful ones fails, once; later reads work again.</summary>
    public static ManualTime FailingOnceAfter(int reads) => new() { _failingRead = reads + 1 };

    public override long GetTimestamp() =>
        Interlocked.Increment(ref _reads) == _failingRead ? throw new ClockBrokeException() : Interlocked.Read(ref _now);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _now, by.Ticks * ticksPerSecond / TimeSpan.TicksPerSecond);
}

internal sealed class ClockBrokeException : Exception;
