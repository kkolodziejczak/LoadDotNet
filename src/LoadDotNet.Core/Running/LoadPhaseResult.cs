using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running.Arrivals;

namespace LoadDotNet.Core.Running;

/// <summary>What a <see cref="LoadPhase"/> measured. Abandoned workers are left out.</summary>
public sealed class LoadPhaseResult
{
    private LoadPhaseResult(TimeSpan window, TimeSpan steadyTime, TimeSpan elapsed, int abandonedWorkers, long? offered, long? dropped, long errors,
        IReadOnlyList<ErrorCount> errorReasons, long steadyOperations, LatencyHistogram latency, TimelineSecond[] timeline, IReadOnlyList<StepResult> steps)
    {
        Steps = steps;
        Offered = offered;
        Dropped = dropped;
        Window = window;
        SteadyTime = steadyTime;
        SteadyOperations = steadyOperations;
        Elapsed = elapsed;
        AbandonedWorkers = abandonedWorkers;
        Errors = errors;
        ErrorReasons = errorReasons;
        LatencyNanoseconds = latency;
        Timeline = timeline;
        Operations = timeline.Sum(second => second.Operations);
    }

    /// <summary>The measured window, as configured.</summary>
    public TimeSpan Window { get; }

    /// <summary>
    /// How long the shape held its level, which throughput is measured over; the whole window when it never held.
    /// </summary>
    public TimeSpan SteadyTime { get; }

    /// <summary>From the start of the window until the last worker finished or was abandoned.</summary>
    public TimeSpan Elapsed { get; }

    /// <summary>Workers still inside a call when the drain timeout ran out.</summary>
    public int AbandonedWorkers { get; }

    /// <summary>
    /// Open model: calls the schedule offered in the window, those that ran and those dropped, whatever became of
    /// the workers. Null for the closed model, which has no schedule.
    /// </summary>
    public long? Offered { get; }

    /// <summary>
    /// Open model: calls that were offered and never made: the queue was full, the pacer could not keep up, or the phase
    /// was over first. Null for the closed model, which never drops a call.
    /// </summary>
    public long? Dropped { get; }

    /// <summary>Calls, failed ones included.</summary>
    public long Operations { get; }

    /// <summary>Calls that started while the shape held a level, failed ones included: see <see cref="SteadyTime"/>.</summary>
    public long SteadyOperations { get; }

    /// <summary>Calls that failed. They are counted, not timed.</summary>
    public long Errors { get; }

    /// <summary>
    /// Why calls failed, the most common reason first. A worker counts up to 64 reasons; errors for reasons past
    /// those are in <see cref="Errors"/> but not listed here.
    /// </summary>
    public IReadOnlyList<ErrorCount> ErrorReasons { get; }

    /// <summary>Latency of each successful call, in nanoseconds.</summary>
    public LatencyHistogram LatencyNanoseconds { get; }

    /// <summary>One entry per second of the window, by the second each call was due in.</summary>
    public IReadOnlyList<TimelineSecond> Timeline { get; }

    /// <summary>
    /// The steps the calls took, each across every worker, and for a mix each user type's whole visits: by user type
    /// in the mix's order, the whole visit first, then the steps in the order they were first seen. Empty for a
    /// workload that is not a mix and took no step.
    /// </summary>
    public IReadOnlyList<StepResult> Steps { get; }

    /// <summary>Operations per second across all workers while the shape held its level, failed calls included.</summary>
    /// <param name="operationsPerInvoke">Operations one call performs; at least 1.</param>
    public double OperationsPerSecond(long operationsPerInvoke) => SteadyOperations * operationsPerInvoke / SteadyTime.TotalSeconds;

    internal static LoadPhaseResult Merge(WorkerRecorder[] recorders, string[]? userNames, int abandonedWorkers, long? offered, long? dropped, LoadProfile profile, TimeSpan elapsed)
    {
        var latency = Merge(recorders.Select(recorder => recorder.Latency));
        var seconds = (int)Math.Ceiling(profile.Duration.TotalSeconds);
        var timeline = Enumerable.Range(0, seconds).Select(second => SumOfSecond(recorders, second)).ToArray();
        var steadyTime = TimeSpan.FromSeconds(new LoadCurve(profile.Shape).SteadySpans().Sum(span => span.End - span.Start));
        return new LoadPhaseResult(profile.Duration, steadyTime, elapsed, abandonedWorkers, offered, dropped, recorders.Sum(recorder => recorder.Errors),
            ErrorTally.Merge([.. recorders.Select(recorder => recorder.ErrorReasons)]), recorders.Sum(recorder => recorder.SteadyOperations), latency, timeline,
            MergeSteps(recorders, userNames));
    }

    private static StepResult[] MergeSteps(WorkerRecorder[] recorders, string[]? userNames) =>
    [
        .. recorders
            .SelectMany(recorder => recorder.Steps)
            .GroupBy(tally => (tally.User, tally.Step))
            .OrderBy(same => same.Key.User)
            .ThenBy(same => same.Key.Step is not null)
            .Select(same => new StepResult(userNames?[same.Key.User], same.Key.Step, same.Sum(tally => tally.Count), same.Sum(tally => tally.Errors),
                Merge(same.Select(tally => tally.Latency)))),
    ];

    private static LatencyHistogram Merge(IEnumerable<LatencyHistogram> histograms)
    {
        var merged = new LatencyHistogram();
        foreach (var histogram in histograms) merged.Add(histogram);
        return merged;
    }

    private static TimelineSecond SumOfSecond(WorkerRecorder[] recorders, int second) =>
        recorders.Select(recorder => recorder.Second(second)).Aggregate(
            new TimelineSecond(0, 0, 0),
            (sum, next) => new(sum.Operations + next.Operations, sum.Successes + next.Successes, sum.SuccessLatencyNanoseconds + next.SuccessLatencyNanoseconds));
}
