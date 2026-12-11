using LoadDotNet.Core.Running;

namespace LoadDotNet.Core.Reporting;

/// <summary>The metrics a load result reports. A new metric is one new entry here.</summary>
public static class LoadMetrics
{
    // Built on each use rather than held in a static field: it is read once per report, and a fresh array keeps
    // mutation testing honest (a static initializer runs only once per test process).
    private static MeasuredMetric[] Catalog =>
    [
        new(new("LoadDotNet.OpsPerSecond", "Ops/s", "Operations per second across all workers while the load held its level, failed calls included", MetricUnit.PerSecond, true, 0),
            source => source.Result.OperationsPerSecond(source.OperationsPerInvoke)),
        Percentile("LoadDotNet.P50", "p50", "Median latency of one call under load", 50, 1),
        Percentile("LoadDotNet.P90", "p90", "90th percentile latency of one call under load", 90, 2),
        Percentile("LoadDotNet.P99", "p99", "99th percentile latency of one call under load", 99, 3),
        new(new("LoadDotNet.Max", "Max", "Slowest successful call under load", MetricUnit.Nanoseconds, false, 4),
            source => source.Result.LatencyNanoseconds.Max),
        new(new(ErrorsId, "Errors", "Calls that failed; counted, not timed", MetricUnit.Count, false, 5),
            source => source.Result.Errors),
        new(new("LoadDotNet.Dropped", "Dropped", "Open model: calls due but never made: the queue was full, the pacer could not keep up, or the phase was over first", MetricUnit.Count, false, 6),
            source => source.Result.Dropped),
    ];

    /// <summary>Id of the metric that counts failed calls.</summary>
    public const string ErrorsId = "LoadDotNet.Errors";

    /// <summary>Every metric, in report order.</summary>
    public static IReadOnlyList<MetricDefinition> All => Catalog.Select(metric => metric.Definition).ToArray();

    internal static IEnumerable<KeyValuePair<string, double>> Measure(LoadPhaseResult result, long operationsPerInvoke)
    {
        var source = new MetricSource(result, operationsPerInvoke);
        return Catalog
            .Select(metric => (metric.Definition.Id, Value: metric.Measure(source)))
            .Where(metric => metric.Value is not null)
            .Select(metric => KeyValuePair.Create(metric.Id, metric.Value!.Value));
    }

    private static MeasuredMetric Percentile(string id, string displayName, string legend, double percentile, int order) =>
        new(new(id, displayName, legend, MetricUnit.Nanoseconds, false, order),
            source => source.Result.LatencyNanoseconds.ValueAtPercentile(percentile));

    private sealed record MetricSource(LoadPhaseResult Result, long OperationsPerInvoke);

    /// <param name="Definition">What the metric means.</param>
    /// <param name="Measure">The metric's value; null when it does not apply to this result, which then leaves it out.</param>
    private sealed record MeasuredMetric(MetricDefinition Definition, Func<MetricSource, double?> Measure);
}
