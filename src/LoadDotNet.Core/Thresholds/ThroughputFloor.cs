using System.Globalization;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Core.Thresholds;

/// <summary>Operations per second must not fall below a floor.</summary>
public sealed class ThroughputFloor : LoadThreshold
{
    private readonly double _operationsPerSecond;

    /// <param name="operationsPerSecond">Greater than zero.</param>
    public ThroughputFloor(double operationsPerSecond)
    {
        if (!(operationsPerSecond > 0 && double.IsFinite(operationsPerSecond)))
            throw new ArgumentOutOfRangeException(nameof(operationsPerSecond), operationsPerSecond, "A floor is a number greater than zero.");
        _operationsPerSecond = operationsPerSecond;
    }

    /// <inheritdoc />
    public override string? Check(LoadPhaseResult result, long operationsPerInvoke)
    {
        ArgumentNullException.ThrowIfNull(result);
        var measured = result.OperationsPerSecond(operationsPerInvoke);
        return measured >= _operationsPerSecond
            ? null
            : string.Create(CultureInfo.InvariantCulture,
                $"throughput {measured:N0} ops/s is below the floor of {_operationsPerSecond:N0} ops/s.");
    }
}
