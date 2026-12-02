namespace LoadDotNet.Core.Running;

/// <summary>
/// Open model: calls arrive at a target rate whether or not earlier calls have finished, as users of a service do.
/// A slow service then builds a queue, and latency, measured from when each call was due, shows it.
/// </summary>
public sealed record ArrivalRate
{
    /// <summary>The highest target rate: beyond it a single pacer thread cannot keep time.</summary>
    public const double MaxPerSecond = 10_000_000;

    private readonly int _maxQueue;

    /// <summary>Creates a target rate.</summary>
    /// <param name="perSecond">Calls per second; greater than 0 and at most <see cref="MaxPerSecond"/>.</param>
    public ArrivalRate(double perSecond)
    {
        if (!(perSecond is > 0 and <= MaxPerSecond))
            throw new ArgumentOutOfRangeException(nameof(perSecond), perSecond, "A rate is greater than 0 and at most MaxPerSecond.");
        PerSecond = perSecond;
    }

    /// <summary>Calls per second, after the ramp-up.</summary>
    public double PerSecond { get; }

    /// <summary>
    /// How many due calls may wait for a free worker; the next one is dropped and counted. 0, the default, allows the
    /// larger of the worker count and 10 ms of arrivals, which absorbs a short pause without drops.
    /// </summary>
    public int MaxQueue
    {
        get => _maxQueue;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _maxQueue = value;
        }
    }
}
