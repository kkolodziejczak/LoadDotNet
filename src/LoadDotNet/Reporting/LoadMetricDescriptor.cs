using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Reports;
using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Reporting;

/// <summary>Shows a <see cref="MetricDefinition"/> as a BenchmarkDotNet metric column, in the table and every exporter.</summary>
internal sealed class LoadMetricDescriptor : IMetricDescriptor
{
    private static readonly Dictionary<string, LoadMetricDescriptor> ById =
        LoadMetrics.All.ToDictionary(definition => definition.Id, definition => new LoadMetricDescriptor(definition));

    private readonly MetricDefinition _definition;

    private LoadMetricDescriptor(MetricDefinition definition) => _definition = definition;

    public string Id => _definition.Id;

    public string DisplayName => _definition.DisplayName;

    public string Legend => _definition.Legend;

    public string NumberFormat => _definition.Unit == MetricUnit.Nanoseconds ? "N1" : "N0";

    public UnitType UnitType => _definition.Unit == MetricUnit.Nanoseconds ? UnitType.Time : UnitType.Dimensionless;

    public string Unit => _definition.Unit switch
    {
        MetricUnit.Nanoseconds => "ns",
        MetricUnit.PerSecond => "/s",
        _ => "",
    };

    public bool TheGreaterTheBetter => _definition.HigherIsBetter;

    public int PriorityInCategory => _definition.Order;

    public bool GetIsAvailable(Metric metric) => true;

    /// <summary>The descriptor of a known metric id; null for ids this version does not know.</summary>
    public static LoadMetricDescriptor? For(string id) => ById.GetValueOrDefault(id) ?? Spike(id);

    // SPIKE: a column per step metric, made from its id.
    private static LoadMetricDescriptor? Spike(string id)
    {
        var parts = id.Split('.');
        if (parts is not ["LoadDotNet", "Step" or "User", var name, var what]) return null;
        var time = what != "Count";
        return new LoadMetricDescriptor(new MetricDefinition(id, $"{name} {what}", $"{parts[1]} {name}: {what}",
            time ? MetricUnit.Nanoseconds : MetricUnit.Count, false, 10 + (parts[1] == "User" ? 100 : 0) + (what == "P99" ? 2 : what == "P50" ? 1 : 0)));
    }
}
