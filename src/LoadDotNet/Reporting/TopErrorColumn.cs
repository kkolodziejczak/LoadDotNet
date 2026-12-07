using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Reporting;

/// <summary>
/// The most common reason calls of a load case failed, after its metric columns. Shown only when a case in the summary
/// had errors; the log lists the other reasons.
/// </summary>
internal sealed class TopErrorColumn : IColumn
{
    private const int MaxLength = 60;

    private TopErrorColumn()
    {
    }

    public static TopErrorColumn Instance { get; } = new();

    public string Id => "LoadDotNet.TopError";

    public string ColumnName => "Top error";

    public string Legend => "Load jobs: the most common reason calls failed, and how many failed for it; the log lists the others";

    public bool AlwaysShow => true;

    public ColumnCategory Category => ColumnCategory.Metric;

    public int PriorityInCategory => LoadMetrics.All.Count;

    public bool IsNumeric => false;

    public UnitType UnitType => UnitType.Dimensionless;

    public bool IsAvailable(Summary summary) => summary.BenchmarksCases.Any(benchmarkCase => LoadDiagnoser.Instance.TopError(benchmarkCase) is not null);

    public bool IsDefault(Summary summary, BenchmarkCase benchmarkCase) => LoadDiagnoser.Instance.TopError(benchmarkCase) is null;

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase) => GetValue(summary, benchmarkCase, SummaryStyle.Default);

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase, SummaryStyle style) =>
        LoadDiagnoser.Instance.TopError(benchmarkCase)?.ToString() is { } top ? Shorten(top) : "-";

    private static string Shorten(string text) => text.Length <= MaxLength ? text : string.Concat(text.AsSpan(0, MaxLength - 1), "…");

    public override string ToString() => ColumnName;
}
