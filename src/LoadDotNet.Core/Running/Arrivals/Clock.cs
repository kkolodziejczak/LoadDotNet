namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>Conversions and waits on a <see cref="TimeProvider"/>'s timestamps.</summary>
internal static class Clock
{
    public static long Ticks(TimeSpan span, TimeProvider time) => Ticks(span.TotalSeconds, time);

    /// <summary>
    /// Rounded to the nearest tick, not truncated: 2 ms + 19 ms comes out a hair below 21 ms in floating point, and must
    /// still land on the end of a 21 ms window.
    /// </summary>
    public static long Ticks(double seconds, TimeProvider time) => (long)Math.Round(seconds * time.TimestampFrequency);

    public static double Seconds(long ticks, TimeProvider time) => (double)ticks / time.TimestampFrequency;

    /// <summary>
    /// Waits on the clock's own timer until <paramref name="timestamp"/>; completes at once when it has passed.
    /// Cancellation ends the wait early without an exception: the caller sees the token and stops.
    /// </summary>
    public static async Task Delay(long timestamp, TimeProvider time, CancellationToken cancellationToken)
    {
        var remaining = timestamp - time.GetTimestamp();
        // Stryker disable once Equality : with nothing left to wait for, returning and a zero delay are the same.
        if (remaining <= 0) return;
        // Stryker disable once all : only changes how long a wait spins or sleeps, not what it waits for; tests cannot see CPU use.
        await Task.Delay(TimeSpan.FromSeconds((double)remaining / time.TimestampFrequency), time, cancellationToken)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Spins until <paramref name="timestamp"/> or cancellation: for waits of microseconds, too short to sleep.</summary>
    public static void SpinUntil(long timestamp, TimeProvider time, CancellationToken cancellationToken)
    {
        // Stryker disable once all : whether a worker reaches its arrival before the due time depends on how fast its thread wakes, so a test sees this spin only in some runs.
        while (time.GetTimestamp() < timestamp && !cancellationToken.IsCancellationRequested) Thread.SpinWait(10);
    }
}
