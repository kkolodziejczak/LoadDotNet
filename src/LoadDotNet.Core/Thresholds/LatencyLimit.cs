using System.Globalization;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Shared;

namespace LoadDotNet.Core.Thresholds;

/// <summary>The latency at a percentile of the successful calls must not exceed a limit.</summary>
public sealed class LatencyLimit : LoadThreshold
{
    private readonly double _percentile;
    private readonly TimeSpan _limit;

    /// <param name="percentile">Greater than 0 and at most 100; 100 is the slowest call.</param>
    /// <param name="limit">Longer than zero.</param>
    public LatencyLimit(double percentile, TimeSpan limit)
    {
        if (!(percentile is > 0 and <= 100))
            throw new ArgumentOutOfRangeException(nameof(percentile), percentile, "A percentile is greater than 0 and at most 100.");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(limit, TimeSpan.Zero);
        _percentile = percentile;
        _limit = limit;
    }

    /// <inheritdoc />
    public override string? Check(LoadPhaseResult result, long operationsPerInvoke)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.LatencyNanoseconds.Count == 0) return $"no successful call, so there is no {Name} latency to check.";
        var measured = result.LatencyNanoseconds.ValueAtPercentile(_percentile);
        var limit = _limit.TotalNanoseconds;
        return measured <= limit
            ? null
            : $"{Name} latency {Durations.Format(measured)} is above the limit of {Durations.Format(limit)}.";
    }

    private string Name => _percentile == 100 ? "max" : string.Create(CultureInfo.InvariantCulture, $"p{_percentile}");
}
