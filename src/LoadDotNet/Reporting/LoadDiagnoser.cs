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
    private readonly ConditionalWeakTable<BenchmarkCase, string> _unreadable = new();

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
        if (ReportOf(results.BenchmarkCase) is not { } report) return [];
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

    /// <summary>Why the report a case's process wrote could not be read; null when it was read, or there was none.</summary>
    public string? WhyUnreadable(BenchmarkCase benchmarkCase) => _unreadable.TryGetValue(benchmarkCase, out var problem) ? problem : null;

    /// <summary>
    /// Called once the summary is printed, when its config has diagnosers: says why reports could not be read, and
    /// forgets the report files of processes that never exited. The summary shows unread reports either way, in
    /// <see cref="TopErrorColumn"/>.
    /// </summary>
    public void DisplayResults(ILogger logger)
    {
        foreach (var (benchmarkCase, problem) in _unreadable) logger.WriteLineError($"// LoadDotNet: {benchmarkCase.DisplayInfo}: {problem}");
        _pendingReports.Clear();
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
        if (ProcessChannel.TakeReport(path, out var problem) is { } report) _reports.AddOrUpdate(benchmarkCase, report);
        else if (problem is not null) _unreadable.AddOrUpdate(benchmarkCase, problem);
    }

    private static bool IsLoadCase(BenchmarkCase benchmarkCase) => LoadEngineFactory.SettingsOf(benchmarkCase.Job) is not null;
}
