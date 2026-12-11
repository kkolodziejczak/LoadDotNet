using BenchmarkDotNet.Running;
using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Reporting;

/// <summary>
/// Writes the steps tables of a summary's load cases as "{class}-report-steps.csv": a row per case and step, latencies
/// in nanoseconds. No file when no case took steps.
/// </summary>
internal sealed class StepsExporter : LoadCsvExporter
{
    private StepsExporter()
    {
    }

    public static StepsExporter Instance { get; } = new();

    public override string Name => "LoadDotNet steps";

    protected override string Kind => "steps";

    protected override string[] Header => ["Case", "Job", "Parameters", "User", "Step", "Count", "Errors", "P50 (ns)", "P90 (ns)", "P99 (ns)"];

    protected override IEnumerable<string[]> Rows(BenchmarkCase benchmarkCase, LoadReport report) =>
        report.Steps.Select(step => (string[])
        [
            .. CaseFields(benchmarkCase), step.User ?? "", step.Step ?? "(visit)",
            Number(step.Count), Number(step.Errors), Number(step.P50), Number(step.P90), Number(step.P99),
        ]);
}
