using System.Globalization;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Helpers;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Reporting;

/// <summary>
/// Writes the steps tables of a summary's load cases as one CSV file next to BenchmarkDotNet's reports,
/// "{class}-report-steps.csv" as BenchmarkDotNet names its own: a row per case and step, latencies in nanoseconds. No file when no case took steps.
/// </summary>
internal sealed class StepsExporter : IExporter
{
    private static readonly string[] Header = ["Case", "Job", "Parameters", "User", "Step", "Count", "Errors", "P50 (ns)", "P90 (ns)", "P99 (ns)"];

    private StepsExporter()
    {
    }

    public static StepsExporter Instance { get; } = new();

    public string Name => "LoadDotNet steps";

    public void ExportToLog(Summary summary, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        foreach (var line in Lines(summary)) logger.WriteLine(line);
    }

    public IEnumerable<string> ExportToFiles(Summary summary, ILogger consoleLogger)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var lines = Lines(summary).ToArray();
        if (lines.Length == 1) return [];
        var path = Path.Combine(summary.ResultsDirectoryPath, $"{FileName(summary)}-report-steps.csv");
        File.WriteAllLines(path, lines);
        return [path];
    }

    /// <summary>The name BenchmarkDotNet's own exporters give a summary's files: its class, or for several its title.</summary>
    private static string FileName(Summary summary) =>
        summary.BenchmarksCases.Select(benchmarkCase => benchmarkCase.Descriptor.Type).Distinct().ToArray() is [var type]
            ? FolderNameHelper.ToFolderName(type)
            : summary.Title;

    private static IEnumerable<string> Lines(Summary summary) =>
        summary.BenchmarksCases
            .SelectMany(benchmarkCase => (LoadDiagnoser.Instance.ReportOf(benchmarkCase)?.Steps ?? []).Select(step => Row(benchmarkCase, step)))
            .Prepend(Header)
            .Select(fields => string.Join(",", fields.Select(Quoted)));

    private static string[] Row(BenchmarkCase benchmarkCase, StepReport step) =>
    [
        benchmarkCase.Descriptor.DisplayInfo, benchmarkCase.Job.ResolvedId, benchmarkCase.Parameters.DisplayInfo, step.User ?? "", step.Step ?? "(visit)",
        Number(step.Count), Number(step.Errors), Number(step.P50), Number(step.P90), Number(step.P99),
    ];

    private static string Number(double? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    /// <summary>A field as CSV reads it: quoted, with its quotes doubled, when it holds a comma, a quote or a line break.</summary>
    private static string Quoted(string field) =>
        field.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{field.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : field;
}
