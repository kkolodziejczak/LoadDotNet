namespace LoadDotNet.Core.Running;

/// <summary>
/// How a phase loads the code under test: its <see cref="Shape"/> over time, and how many workers make the calls.
/// Closed model, a <see cref="LoadShape.Workers"/> shape: as many workers as the shape's level call back to back.
/// Open model, a <see cref="LoadShape.Rate"/> shape: calls arrive at the shape's rate whether or not earlier ones
/// finished, and <see cref="Workers"/> is how many may run at once.
/// </summary>
public sealed record LoadProfile
{
    private readonly TimeSpan _drainTimeout = TimeSpan.FromSeconds(10);
    private readonly int _maxQueue;

    /// <summary>A closed-model profile: <paramref name="workers"/> callers, each calling back to back for <paramref name="duration"/>.</summary>
    /// <param name="workers">Concurrent callers; at least 1.</param>
    /// <param name="duration">Measured window; longer than zero.</param>
    public LoadProfile(int workers, TimeSpan duration)
        : this(workers, LoadShape.Workers(workers).Hold(duration))
    {
    }

    /// <summary>A profile that follows a shape.</summary>
    /// <param name="workers">
    /// Concurrent callers; at least 1. Closed model: at least the shape's peak, since a worker makes the calls of one
    /// level. Open model: the most calls in flight at once.
    /// </param>
    /// <param name="shape">The load over time; at least one stage.</param>
    public LoadProfile(int workers, LoadShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workers);
        if (shape.Stages.Count == 0) throw new ArgumentException("A shape needs at least one stage.", nameof(shape));
        if (!shape.IsOpen && workers < shape.Peak)
            throw new ArgumentOutOfRangeException(nameof(workers), workers, "A closed-model profile needs a worker for each worker of the shape's peak.");
        Workers = workers;
        Shape = shape;
    }

    /// <summary>Concurrent callers: in the open model, the most calls in flight at once.</summary>
    public int Workers { get; }

    /// <summary>The load over time.</summary>
    public LoadShape Shape { get; }

    /// <summary>Measured window: the shape's duration. No call starts after it ends.</summary>
    public TimeSpan Duration => Shape.Duration;

    /// <summary>
    /// Open model: how many due calls may wait for a free worker; the next one is dropped and counted. 0, the default,
    /// allows the larger of the worker count and 10 ms of arrivals at the shape's peak, which absorbs a short pause
    /// without drops. Not negative; only for a rate shape.
    /// </summary>
    public int MaxQueue
    {
        get => _maxQueue;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (value > 0 && !Shape.IsOpen) throw new ArgumentException("MaxQueue is for the open model, a rate shape.", nameof(value));
            _maxQueue = value;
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
