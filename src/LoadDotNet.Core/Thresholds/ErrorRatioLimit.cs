using System.Globalization;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Core.Thresholds;

/// <summary>The share of calls that failed must not exceed a limit.</summary>
public sealed class ErrorRatioLimit : LoadThreshold
{
    private readonly double _ratio;

    /// <param name="ratio">From 0 (no failed call allowed) to 1 (every call may fail).</param>
    public ErrorRatioLimit(double ratio)
    {
        if (!(ratio is >= 0 and <= 1))
            throw new ArgumentOutOfRangeException(nameof(ratio), ratio, "A ratio is from 0 to 1.");
        _ratio = ratio;
    }

    /// <inheritdoc />
    public override string? Check(LoadPhaseResult result, long operationsPerInvoke)
    {
        ArgumentNullException.ThrowIfNull(result);
        // Decimal, not double: 0.29 × 100 must be 29, and in doubles it comes out below.
        if (result.Errors <= (decimal)_ratio * result.Operations) return null;
        return string.Create(CultureInfo.InvariantCulture,
            $"{result.Errors:N0} of {result.Operations:N0} calls failed ({(double)result.Errors / result.Operations:0.##%}), above the limit of {_ratio:0.##%}.");
    }
}
