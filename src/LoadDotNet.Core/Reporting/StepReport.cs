using LoadDotNet.Core.Recording;

namespace LoadDotNet.Core.Reporting;

/// <summary>One row of the steps table: a step, or with no <see cref="Step"/> the whole visits of one user type.</summary>
/// <param name="User">The user type of a mix; null for a workload that is not a mix.</param>
/// <param name="Step">The step; null for the whole visit, pauses included.</param>
/// <param name="Count">How many ran, failed ones included.</param>
/// <param name="Errors">How many failed; counted, not timed.</param>
/// <param name="P50">Median latency of the ones that succeeded, in nanoseconds; null when none did.</param>
/// <param name="P90">90th percentile latency, in nanoseconds; null when none succeeded.</param>
/// <param name="P99">99th percentile latency, in nanoseconds; null when none succeeded.</param>
public sealed record StepReport(string? User, string? Step, long Count, long Errors, double? P50, double? P90, double? P99)
{
    internal static StepReport From(StepResult result) => new(result.User, result.Step, result.Count, result.Errors,
        Percentile(result, 50), Percentile(result, 90), Percentile(result, 99));

    private static double? Percentile(StepResult result, double percentile) =>
        result.LatencyNanoseconds.Count == 0 ? null : result.LatencyNanoseconds.ValueAtPercentile(percentile);
}
