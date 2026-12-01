namespace LoadDotNet.Core.Reporting;

/// <summary>What a metric's number means.</summary>
public enum MetricUnit
{
    /// <summary>A count of things.</summary>
    Count,

    /// <summary>Things per second.</summary>
    PerSecond,

    /// <summary>A duration in nanoseconds.</summary>
    Nanoseconds,
}

/// <summary>One number of a load result, as reports show it.</summary>
/// <param name="Id">Stable identifier, also used in exported files.</param>
/// <param name="DisplayName">Column header.</param>
/// <param name="Legend">One-line explanation.</param>
/// <param name="Unit">What the number means.</param>
/// <param name="HigherIsBetter">Whether a larger value is the better one.</param>
/// <param name="Order">Position among the load metrics, lowest first.</param>
public sealed record MetricDefinition(string Id, string DisplayName, string Legend, MetricUnit Unit, bool HigherIsBetter, int Order);
