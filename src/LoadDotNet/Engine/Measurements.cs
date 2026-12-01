using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Reports;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Engine;

/// <summary>How a load phase is handed to BenchmarkDotNet's own statistics.</summary>
internal static class Measurements
{
    /// <summary>
    /// One measurement for the whole window: the successful operations and the sum of their latency. BenchmarkDotNet's
    /// Mean is then the mean latency of one operation under load, so its Ratio against a micro job is the slowdown under
    /// load. One measurement, not one per second: BenchmarkDotNet averages measurements with equal weight, which would
    /// let a second with few calls count as much as a second with many. Empty when no call succeeded.
    /// </summary>
    public static IReadOnlyList<Measurement> Of(LoadPhaseResult result, long operationsPerInvoke)
    {
        var successes = result.Timeline.Sum(second => second.Successes);
        var latency = result.Timeline.Sum(second => second.SuccessLatencyNanoseconds);
        return successes == 0
            ? []
            : [new Measurement(0, IterationMode.Workload, IterationStage.Actual, 1, successes * operationsPerInvoke, latency)];
    }

    /// <summary>Failed calls per operation: what BenchmarkDotNet's exception diagnoser shows.</summary>
    public static double ExceptionFrequency(LoadPhaseResult result, long operationsPerInvoke) =>
        result.Operations == 0 ? 0 : (double)result.Errors / (result.Operations * operationsPerInvoke);
}
