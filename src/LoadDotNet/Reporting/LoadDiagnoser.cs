using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Analysers;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Validators;
using LoadDotNet.Core.Reporting;
using LoadDotNet.Engine;
using LoadDotNet.Transport;
using LoadDotNet.Validation;

namespace LoadDotNet.Reporting;

/// <summary>
/// Brings each load case's report back to the host and turns it into BenchmarkDotNet metrics, so the summary table
/// and every exporter (CSV, HTML, JSON, Markdown) show the load numbers.
/// </summary>
internal sealed class LoadDiagnoser : IDiagnoser
{
    private readonly ConcurrentDictionary<BenchmarkCase, string> _pendingReports = new();
    private readonly ConditionalWeakTable<BenchmarkCase, LoadReport> _reports = new();
    private readonly ConditionalWeakTable<BenchmarkCase, string> _lost = new();
    private readonly ConcurrentQueue<string> _untold = new();
    private readonly ConcurrentQueue<(BenchmarkCase Case, LoadReport Report)> _unshownSteps = new();

    private LoadDiagnoser()
    {
    }

    public static LoadDiagnoser Instance { get; } = new();

    public IEnumerable<string> Ids => ["LoadDotNet"];

    public IEnumerable<IExporter> Exporters => [StepsExporter.Instance, TimelineExporter.Instance];

    public IEnumerable<IAnalyser> Analysers => [];

    public RunMode GetRunMode(BenchmarkCase benchmarkCase) => IsLoadCase(benchmarkCase) ? RunMode.NoOverhead : RunMode.None;

    /// <summary>
    /// Before a load case's process starts, hands it its settings and a file to write its report to; when the process
    /// exits, takes the report. Taking it at exit, not in <see cref="ProcessResults"/>, also cleans up after cases
    /// that failed: BenchmarkDotNet asks failed cases for no results.
    /// </summary>
    public void Handle(HostSignal signal, DiagnoserActionParameters parameters)
    {
        if (signal == HostSignal.BeforeProcessStart) OpenChannel(parameters);
        else if (signal == HostSignal.AfterProcessExit) TakeReport(parameters.BenchmarkCase);
    }

    /// <summary>
    /// Called for each case that succeeded. A load case that succeeded must have written a report: one that is missing
    /// was lost, and the summary says so.
    /// </summary>
    public IEnumerable<Metric> ProcessResults(DiagnoserResults results)
    {
        var benchmarkCase = results.BenchmarkCase;
        if (ReportOf(benchmarkCase) is not { } report)
        {
            if (IsLoadCase(benchmarkCase) && WhyNoReport(benchmarkCase) is null) Lose(benchmarkCase, "it passed, but its process left no report.");
            return [];
        }
        return report.Metrics
            .Select(metric => (Descriptor: LoadMetricDescriptor.For(metric.Key), metric.Value))
            .Where(metric => metric.Descriptor is not null)
            .Select(metric => new Metric(metric.Descriptor!, metric.Value))
            .ToArray();
    }

    /// <summary>
    /// The report a case's process wrote, for <see cref="TopErrorColumn"/>, failed cases included; null when the case
    /// is not a load case or wrote none. Kept as long as the case is, so a summary exported again after the run still
    /// shows it.
    /// </summary>
    public LoadReport? ReportOf(BenchmarkCase benchmarkCase) => _reports.TryGetValue(benchmarkCase, out var report) ? report : null;

    /// <summary>
    /// Why a load case shows no report: the one its process wrote could not be read, or it passed and left none. Null
    /// when it has a report, or ended before it measured.
    /// </summary>
    public string? WhyNoReport(BenchmarkCase benchmarkCase) => _lost.TryGetValue(benchmarkCase, out var problem) ? problem : null;

    /// <summary>
    /// Called once a summary is printed, when its config has diagnosers: shows the steps table of each case that took
    /// steps, says why reports were lost, each once since the last summary, and forgets the report files of processes
    /// that never exited. The summary shows lost reports either way, in <see cref="TopErrorColumn"/>.
    /// </summary>
    public void DisplayResults(ILogger logger)
    {
        while (_unshownSteps.TryDequeue(out var steps)) ShowSteps(logger, steps.Case, steps.Report);
        while (_untold.TryDequeue(out var lost)) logger.WriteLineError($"// LoadDotNet: {lost}");
        _pendingReports.Clear();
    }

    private static void ShowSteps(ILogger logger, BenchmarkCase benchmarkCase, LoadReport report)
    {
        var parameters = benchmarkCase.HasParameters ? $" {benchmarkCase.Parameters.DisplayInfo}" : "";
        logger.WriteLineHeader($"// * LoadDotNet steps: {benchmarkCase.Descriptor.DisplayInfo}: {benchmarkCase.Job.ResolvedId}{parameters} *");
        foreach (var line in StepsTable.Lines(report.Steps)) logger.WriteLine(line);
        logger.WriteLine();
    }

    public IEnumerable<ValidationError> Validate(ValidationParameters validationParameters) =>
        LoadCaseRules.Check(validationParameters.Benchmarks);

    private void OpenChannel(DiagnoserActionParameters parameters)
    {
        if (parameters.Process is null || LoadEngineFactory.SettingsOf(parameters.BenchmarkCase.Job) is not { } settings) return;
        _pendingReports[parameters.BenchmarkCase] = ProcessChannel.Open(parameters.Process.StartInfo, settings);
    }

    private void TakeReport(BenchmarkCase benchmarkCase)
    {
        if (!_pendingReports.TryRemove(benchmarkCase, out var path)) return;
        // Each launch of a case replaces what an earlier one left, report or problem.
        _reports.Remove(benchmarkCase);
        _lost.Remove(benchmarkCase);
        if (ProcessChannel.TakeReport(path, out var problem) is { } report)
        {
            _reports.Add(benchmarkCase, report);
            if (report.Steps.Count > 0) _unshownSteps.Enqueue((benchmarkCase, report));
        }
        else if (problem is not null) Lose(benchmarkCase, problem);
    }

    /// <summary>Marks a case's report lost, for the summary, and for the next diagnoser output to say why.</summary>
    private void Lose(BenchmarkCase benchmarkCase, string problem)
    {
        _lost.AddOrUpdate(benchmarkCase, problem);
        _untold.Enqueue($"{benchmarkCase.DisplayInfo}: {problem}");
    }

    private static bool IsLoadCase(BenchmarkCase benchmarkCase) => LoadEngineFactory.SettingsOf(benchmarkCase.Job) is not null;
}
