namespace LoadDotNet.Core.Running;

/// <summary>
/// Closed model: <see cref="Workers"/> callers, each calling back to back for <see cref="Duration"/>. With a
/// <see cref="RampUp"/>, the workers start one after another across it instead of all at once.
/// </summary>
public sealed record LoadProfile
{
    private readonly TimeSpan _drainTimeout = TimeSpan.FromSeconds(10);
    private readonly TimeSpan _rampUp;

    /// <summary>Creates a closed-model profile.</summary>
    /// <param name="workers">Concurrent callers; at least 1.</param>
    /// <param name="duration">Measured window; longer than zero.</param>
    public LoadProfile(int workers, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workers);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        Workers = workers;
        Duration = duration;
    }

    /// <summary>Concurrent callers.</summary>
    public int Workers { get; }

    /// <summary>Measured window. No call starts after it ends.</summary>
    public TimeSpan Duration { get; }

    /// <summary>
    /// The start of the window over which the workers start, evenly spaced: worker i of n starts at i/n of it. Calls
    /// in it count for latency and errors but not for throughput, which is measured after it. Default zero (all
    /// start together); not negative, and shorter than <see cref="Duration"/>.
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
