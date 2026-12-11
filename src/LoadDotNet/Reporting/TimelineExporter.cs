using BenchmarkDotNet.Running;
using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Reporting;

/// <summary>
/// Writes each second of a summary's load cases' measured windows as "{class}-report-timeline.csv": a row per case and
/// second, counted from the start of the window. The last second of a window that is not a whole number of seconds is
/// only part of one. No file when no load case reported.
/// </summary>
internal sealed class TimelineExporter : LoadCsvExporter
{
    private TimelineExporter()
    {
    }

    public static TimelineExporter Instance { get; } = new();

    public override string Name => "LoadDotNet timeline";

    protected override string Kind => "timeline";

    protected override string[] Header => ["Case", "Job", "Parameters", "Second", "Calls", "Errors", "Mean (ns)"];

    protected override IEnumerable<string[]> Rows(BenchmarkCase benchmarkCase, LoadReport report) =>
        report.Timeline.Select((second, index) => (string[])
        [
            .. CaseFields(benchmarkCase), Number(index), Number(second.Operations), Number(second.Operations - second.Successes), Number(Mean(second)),
        ]);

    /// <summary>The mean latency of the second's successful calls, to the nanosecond; null when none succeeded.</summary>
    private static double? Mean(TimelineSecond second) =>
        second.Successes == 0 ? null : Math.Round((double)second.SuccessLatencyNanoseconds / second.Successes);
}
