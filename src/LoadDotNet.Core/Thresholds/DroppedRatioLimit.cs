using System.Globalization;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Core.Thresholds;

/// <summary>
/// Open model: the share of arrivals dropped, because every worker was busy and the queue was full, must not exceed a
/// limit. A dropped arrival means the target rate was not offered. The closed model drops nothing and always passes.
/// </summary>
public sealed class DroppedRatioLimit : LoadThreshold
{
    private readonly double _ratio;

    /// <param name="ratio">From 0 (no dropped arrival allowed) to 1 (any number may be dropped).</param>
    public DroppedRatioLimit(double ratio)
    {
        if (!(ratio is >= 0 and <= 1))
            throw new ArgumentOutOfRangeException(nameof(ratio), ratio, "A ratio is from 0 to 1.");
        _ratio = ratio;
    }

    /// <inheritdoc />
    public override string? Check(LoadPhaseResult result, long operationsPerInvoke)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Dropped is not { } dropped || result.Offered is not { } offered) return null;
        // The share as a division: rounded once, so 29 of 100 equals a limit of 0.29, and 1 of 1 exceeds 0.9999999999999999.
        if (dropped == 0 || (double)dropped / offered <= _ratio) return null;
        return string.Create(CultureInfo.InvariantCulture,
            $"{dropped:N0} of {offered:N0} arrivals were dropped ({(double)dropped / offered:0.##%}) because every worker was busy and the queue was full, the pacer could not keep up, or the phase was over first, above the limit of {_ratio:0.##%}.");
    }
}
