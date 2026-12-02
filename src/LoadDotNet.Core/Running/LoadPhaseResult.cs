using LoadDotNet.Core.Recording;

namespace LoadDotNet.Core.Running;

/// <summary>What a <see cref="LoadPhase"/> measured. Abandoned workers are left out.</summary>
public sealed class LoadPhaseResult
{
    private LoadPhaseResult(TimeSpan window, TimeSpan elapsed, int abandonedWorkers, long errors, LatencyHistogram latency, TimelineSecond[] timeline)
    {
        Window = window;
        Elapsed = elapsed;
        AbandonedWorkers = abandonedWorkers;
        Errors = errors;
        LatencyNanoseconds = latency;
        Timeline = timeline;
        Operations = timeline.Sum(second => second.Operations);
    }

    /// <summary>The measured window, as configured.</summary>
    public TimeSpan Window { get; }

    /// <summary>From the start of the window until the last worker finished or was abandoned.</summary>
    public TimeSpan Elapsed { get; }

    /// <summary>Workers still inside a call when the drain timeout ran out.</summary>
    public int AbandonedWorkers { get; }

    /// <summary>Calls, failed ones included.</summary>
    public long Operations { get; }

    /// <summary>Calls that failed. They are counted, not timed.</summary>
    public long Errors { get; }

    /// <summary>Latency of each successful call, in nanoseconds.</summary>
    public LatencyHistogram LatencyNanoseconds { get; }

    /// <summary>One entry per second of the window, by the second each call started in.</summary>
    public IReadOnlyList<TimelineSecond> Timeline { get; }

    /// <summary>Operations per second across all workers, failed calls included.</summary>
    /// <param name="operationsPerInvoke">Operations one call performs; at least 1.</param>
    public double OperationsPerSecond(long operationsPerInvoke) => Operations * operationsPerInvoke / Window.TotalSeconds;

    internal static LoadPhaseResult Merge(WorkerRecorder[] recorders, int abandonedWorkers, TimeSpan window, TimeSpan elapsed)
    {
        var latency = new LatencyHistogram();
        foreach (var recorder in recorders) latency.Add(recorder.Latency);
        var seconds = (int)Math.Ceiling(window.TotalSeconds);
        var timeline = Enumerable.Range(0, seconds).Select(second => SumOfSecond(recorders, second)).ToArray();
        return new LoadPhaseResult(window, elapsed, abandonedWorkers, recorders.Sum(recorder => recorder.Errors), latency, timeline);
    }

    private static TimelineSecond SumOfSecond(WorkerRecorder[] recorders, int second) =>
        recorders.Select(recorder => recorder.Second(second)).Aggregate(
            new TimelineSecond(0, 0, 0),
            (sum, next) => new(sum.Operations + next.Operations, sum.Successes + next.Successes, sum.SuccessLatencyNanoseconds + next.SuccessLatencyNanoseconds));
}
