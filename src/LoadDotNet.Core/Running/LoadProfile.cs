namespace LoadDotNet.Core.Running;

/// <summary>
/// How a phase loads the code under test. Closed model, the default: <see cref="Workers"/> callers, each calling back
/// to back for <see cref="Duration"/>. Open model, with a <see cref="Rate"/>: calls arrive at that rate whether or not
/// earlier ones finished, and <see cref="Workers"/> is how many may run at once.
/// </summary>
public sealed record LoadProfile
{
    private readonly TimeSpan _drainTimeout = TimeSpan.FromSeconds(10);
    private readonly TimeSpan _rampUp;

    /// <summary>Creates a closed-model profile; set <see cref="Rate"/> for the open model.</summary>
    /// <param name="workers">Concurrent callers; at least 1.</param>
    /// <param name="duration">Measured window; longer than zero.</param>
    public LoadProfile(int workers, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workers);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        Workers = workers;
        Duration = duration;
    }

    /// <summary>Concurrent callers: in the open model, the most calls in flight at once.</summary>
    public int Workers { get; }

    /// <summary>Open model: the target rate calls arrive at. Null, the default, for the closed model.</summary>
    public ArrivalRate? Rate { get; init; }

    /// <summary>Measured window. No call starts after it ends.</summary>
    public TimeSpan Duration { get; }

    /// <summary>
    /// The start of the window over which the load builds up. Closed model: the workers start evenly spaced, worker i
    /// of n at i/n of it. Open model: the rate rises linearly from 0 to <see cref="Rate"/>. Calls in it count for
    /// latency and errors but not for throughput, which is measured after it. Default zero; not negative, and shorter
    /// than <see cref="Duration"/>.
    /// </summary>
    public TimeSpan RampUp
    {
        get => _rampUp;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, Duration);
            _rampUp = value;
        }
    }

    /// <summary>
    /// How long to wait for calls still running when the window ends. Workers still inside a call after that are
    /// abandoned and left out of the result. Default 10 seconds; not negative.
    /// </summary>
    public TimeSpan DrainTimeout
    {
        get => _drainTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            _drainTimeout = value;
        }
    }
}
