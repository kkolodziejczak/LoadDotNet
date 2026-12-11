using System.Globalization;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Helpers;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Reporting;

/// <summary>
/// A CSV file of a summary's load cases next to BenchmarkDotNet's reports, "{class}-report-{kind}.csv" as BenchmarkDotNet
/// names its own: a header, then the rows each case's report gives. No file when no case gives a row.
/// </summary>
internal abstract class LoadCsvExporter : IExporter
{
    public abstract string Name { get; }

    /// <summary>The end of the file name: "steps" for "{class}-report-steps.csv".</summary>
    protected abstract string Kind { get; }

    protected abstract string[] Header { get; }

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
        var path = Path.Combine(summary.ResultsDirectoryPath, $"{FileName(summary)}-report-{Kind}.csv");
        File.WriteAllLines(path, lines);
        return [path];
    }

    /// <summary>The rows of one case, each field as it reads, before quoting.</summary>
    protected abstract IEnumerable<string[]> Rows(BenchmarkCase benchmarkCase, LoadReport report);

    /// <summary>The fields every row starts with, which say which case it is.</summary>
    protected static string[] CaseFields(BenchmarkCase benchmarkCase) =>
        [benchmarkCase.Descriptor.DisplayInfo, benchmarkCase.Job.ResolvedId, benchmarkCase.Parameters.DisplayInfo];

    protected static string Number(double? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    /// <summary>The name BenchmarkDotNet's own exporters give a summary's files: its class, or for several its title.</summary>
    private static string FileName(Summary summary) =>
        summary.BenchmarksCases.Select(benchmarkCase => benchmarkCase.Descriptor.Type).Distinct().ToArray() is [var type]
            ? FolderNameHelper.ToFolderName(type)
            : summary.Title;

    private IEnumerable<string> Lines(Summary summary) =>
        summary.BenchmarksCases
            .SelectMany(benchmarkCase => LoadDiagnoser.Instance.ReportOf(benchmarkCase) is { } report ? Rows(benchmarkCase, report) : [])
            .Prepend(Header)
            .Select(fields => string.Join(",", fields.Select(Quoted)));

    /// <summary>A field as CSV reads it: quoted, with its quotes doubled, when it holds a comma, a quote or a line break.</summary>
    private static string Quoted(string field) =>
        field.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{field.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : field;
}
