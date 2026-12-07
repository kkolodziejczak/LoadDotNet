using System.Collections.Concurrent;
using BenchmarkDotNet.Analysers;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Validators;
using LoadDotNet.Core.Recording;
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
    private readonly ConcurrentDictionary<BenchmarkCase, LoadReport> _reports = new();
    private readonly ConcurrentDictionary<BenchmarkCase, ErrorCount> _topErrors = new();

    private LoadDiagnoser()
    {
    }

    public static LoadDiagnoser Instance { get; } = new();

    public IEnumerable<string> Ids => ["LoadDotNet"];

    public IEnumerable<IExporter> Exporters => [];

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

    public IEnumerable<Metric> ProcessResults(DiagnoserResults results)
    {
        if (!_reports.TryRemove(results.BenchmarkCase, out var report)) return [];
        if (report.ErrorReasons is [var top, ..]) _topErrors[results.BenchmarkCase] = top;
        return report.Metrics
            .Select(metric => (Descriptor: LoadMetricDescriptor.For(metric.Key), metric.Value))
            .Where(metric => metric.Descriptor is not null)
            .Select(metric => new Metric(metric.Descriptor!, metric.Value))
            .ToArray();
    }

    /// <summary>
    /// The most common reason a case's calls failed, for <see cref="TopErrorColumn"/>; null when none failed. Kept until
    /// <see cref="DisplayResults"/>, which BenchmarkDotNet calls after it has built the summary table.
    /// </summary>
    public ErrorCount? TopError(BenchmarkCase benchmarkCase) => _topErrors.GetValueOrDefault(benchmarkCase);

    /// <summary>
    /// Called once the summary is printed: drops the reports of cases that failed and were never asked for results,
    /// and the reasons the summary table has shown.
    /// </summary>
    public void DisplayResults(ILogger logger)
    {
        _pendingReports.Clear();
        _reports.Clear();
        _topErrors.Clear();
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
        if (_pendingReports.TryRemove(benchmarkCase, out var path) && ProcessChannel.TakeReport(path) is { } report)
            _reports[benchmarkCase] = report;
    }

    private static bool IsLoadCase(BenchmarkCase benchmarkCase) => LoadEngineFactory.SettingsOf(benchmarkCase.Job) is not null;
}
