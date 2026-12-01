using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Reports;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Engine;

/// <summary>How a load phase is handed to BenchmarkDotNet's own statistics.</summary>
internal static class Measurements
{
    /// <summary>
    /// One measurement per second of the window: the successful operations of that second and the sum of their
    /// latency. BenchmarkDotNet's Mean is then the mean latency of one operation under load, so its Ratio against a
    /// micro job is the slowdown under load, and its measurements exporter holds the per-second timeline.
    /// Seconds without a successful call are left out.
    /// </summary>
    public static IReadOnlyList<Measurement> PerSecond(LoadPhaseResult result, long operationsPerInvoke) =>
        result.Timeline
            .Select((second, index) => (Second: second, Index: index))
            .Where(entry => entry.Second.Successes > 0)
            .Select(entry => new Measurement(0, IterationMode.Workload, IterationStage.Actual, entry.Index + 1,
                entry.Second.Successes * operationsPerInvoke, entry.Second.SuccessLatencyNanoseconds))
            .ToArray();

    public static ThreadingStats Threading(ThreadingStats before, ThreadingStats after, long operations) =>
        new(after.CompletedWorkItemCount - before.CompletedWorkItemCount, after.LockContentionCount - before.LockContentionCount, operations);
}
