namespace LoadDotNet.Core.Recording;

/// <summary>
/// What one worker observed. Owned by that worker alone while it runs, so recording needs no synchronisation.
/// Errors are counted, not timed.
/// </summary>
internal sealed class WorkerRecorder
{
    private readonly long _ticksPerSecond;
    private readonly long[] _operations;
    private readonly long[] _successes;
    private readonly long[] _successLatency;

    /// <param name="seconds">Seconds of the window, rounded up: every call starts inside one of them.</param>
    /// <param name="ticksPerSecond">Frequency of the clock the start times come from.</param>
    public WorkerRecorder(int seconds, long ticksPerSecond)
    {
        _ticksPerSecond = ticksPerSecond;
        _operations = new long[seconds];
        _successes = new long[seconds];
        _successLatency = new long[seconds];
    }

    public LatencyHistogram Latency { get; } = new();

    public long Errors { get; private set; }

    /// <param name="startedTicks">When the call started, in clock ticks from the start of the window.</param>
    /// <param name="latencyNanoseconds">How long the call took.</param>
    /// <param name="failed">Whether the call failed.</param>
    public void Record(long startedTicks, long latencyNanoseconds, bool failed)
    {
        var second = (int)(startedTicks / _ticksPerSecond);
        _operations[second]++;
        if (failed)
        {
            Errors++;
            return;
        }
        _successes[second]++;
        _successLatency[second] += latencyNanoseconds;
        Latency.Record(latencyNanoseconds);
    }

    public TimelineSecond Second(int second) => new(_operations[second], _successes[second], _successLatency[second]);
}
