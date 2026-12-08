using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Reporting;

/// <summary>
/// The most common reason calls of a load case failed, after its metric columns. Shown only when a case in the summary
/// had errors, or lost its report; the log lists the other reasons. A row without a load report, a micro-benchmark's or
/// a case that ended before it measured, shows NA, one whose report could not be read, or that passed without one,
/// shows "report lost", and a case whose calls all succeeded shows "-".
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

    public bool IsAvailable(Summary summary) => summary.BenchmarksCases.Any(benchmarkCase => !IsDefault(summary, benchmarkCase));

    public bool IsDefault(Summary summary, BenchmarkCase benchmarkCase) => TopError(benchmarkCase) is null && !IsLost(benchmarkCase);

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase) => GetValue(summary, benchmarkCase, SummaryStyle.Default);

    public string GetValue(Summary summary, BenchmarkCase benchmarkCase, SummaryStyle style) =>
        LoadDiagnoser.Instance.ReportOf(benchmarkCase) switch
        {
            null => IsLost(benchmarkCase) ? "report lost" : "NA",
            { ErrorReasons: [var top, ..] } => Shorten(top.ToString().Replace('|', '¦')),
            _ => "-",
        };

    private static bool IsLost(BenchmarkCase benchmarkCase) => LoadDiagnoser.Instance.WhyNoReport(benchmarkCase) is not null;

    private static ErrorCount? TopError(BenchmarkCase benchmarkCase) =>
        LoadDiagnoser.Instance.ReportOf(benchmarkCase)?.ErrorReasons is [var top, ..] ? top : null;

    /// <summary>A text too long ends in "…", never in half a character.</summary>
    private static string Shorten(string text)
    {
        if (text.Length <= MaxLength) return text;
        var kept = char.IsHighSurrogate(text[MaxLength - 2]) ? MaxLength - 2 : MaxLength - 1;
        return string.Concat(text.AsSpan(0, kept), "…");
    }

    public override string ToString() => ColumnName;
}
