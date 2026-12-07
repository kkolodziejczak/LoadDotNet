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
        // The share as a division: rounded once, so 29 of 100 equals a limit of 0.29, and 1 of 1 exceeds 0.9999999999999999.
        if (result.Errors == 0 || (double)result.Errors / result.Operations <= _ratio) return null;
        return string.Create(CultureInfo.InvariantCulture,
            $"{result.Errors:N0} of {result.Operations:N0} calls failed ({(double)result.Errors / result.Operations:0.##%}), above the limit of {_ratio:0.##%}. Most often: {result.ErrorReasons[0]}");
    }
}
