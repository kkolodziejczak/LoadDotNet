namespace LoadDotNet.Core.Recording;

/// <summary>
/// What one worker observed. Owned by that worker alone while it runs, so recording needs no synchronisation.
/// Errors are counted by reason, not timed.
/// </summary>
internal sealed class WorkerRecorder
{
    private readonly long _ticksPerSecond;
    private readonly long _steadyFromTicks;
    private readonly long[] _operations;
    private readonly long[] _successes;
    private readonly long[] _successLatency;

    /// <param name="seconds">Seconds of the window, rounded up: every call starts inside one of them.</param>
    /// <param name="ticksPerSecond">Frequency of the clock the start times come from.</param>
    /// <param name="steadyFromTicks">When the ramp-up ends, in clock ticks from the start of the window.</param>
    public WorkerRecorder(int seconds, long ticksPerSecond, long steadyFromTicks)
    {
        _ticksPerSecond = ticksPerSecond;
        _steadyFromTicks = steadyFromTicks;
        _operations = new long[seconds];
        _successes = new long[seconds];
        _successLatency = new long[seconds];
    }

    public LatencyHistogram Latency { get; } = new();

    public long Errors { get; private set; }

    public ErrorTally ErrorReasons { get; } = new();

    /// <summary>Calls that started after the ramp-up, failed ones included.</summary>
    public long SteadyOperations { get; private set; }

    /// <param name="startedTicks">When the call started, in clock ticks from the start of the window.</param>
    /// <param name="latencyNanoseconds">How long the call took.</param>
    /// <param name="failure">Why the call failed; null when it succeeded.</param>
    public void Record(long startedTicks, long latencyNanoseconds, string? failure)
    {
        var second = (int)(startedTicks / _ticksPerSecond);
        _operations[second]++;
        if (startedTicks >= _steadyFromTicks) SteadyOperations++;
        if (failure is not null)
        {
            Errors++;
            ErrorReasons.Add(failure);
            return;
        }
        _successes[second]++;
        _successLatency[second] += latencyNanoseconds;
        Latency.Record(latencyNanoseconds);
    }

    /// <summary>The steps and visits recorded, in the order each was first seen.</summary>
    public IReadOnlyList<StepTally> Steps => _steps;

    private readonly List<StepTally> _steps = [];
    private readonly Dictionary<(int User, string? Step), StepTally> _stepsByKey = [];

    /// <summary>Records a visit of a mix as one of its user type.</summary>
    /// <param name="user">Which user type made it.</param>
    /// <param name="latencyNanoseconds">How long it took; null when it failed.</param>
    public void RecordVisit(int user, long? latencyNanoseconds) => Tally(user, null).Add(latencyNanoseconds);

    /// <summary>Records the steps a call took.</summary>
    /// <param name="user">Which user type made the call; 0 for a workload that is not a mix.</param>
    /// <param name="steps">The steps.</param>
    public void RecordSteps(int user, StepRecord[] steps)
    {
        foreach (var step in steps) Tally(user, step.Name).Add(step.LatencyNanoseconds);
    }

    private StepTally Tally(int user, string? step)
    {
        if (_stepsByKey.TryGetValue((user, step), out var tally)) return tally;
        tally = new StepTally(user, step);
        _stepsByKey.Add((user, step), tally);
        _steps.Add(tally);
        return tally;
    }

    public TimelineSecond Second(int second) => new(_operations[second], _successes[second], _successLatency[second]);
}
