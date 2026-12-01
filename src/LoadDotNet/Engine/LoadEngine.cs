using System.Globalization;
using BenchmarkDotNet.Characteristics;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Reports;
using LoadDotNet.Binding;
using LoadDotNet.Configuration;
using LoadDotNet.Core.Reporting;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Workloads;
using LoadDotNet.Transport;
using LoadDotNet.Validation;
using Perfolizer.Mathematics.OutlierDetection;

namespace LoadDotNet.Engine;

/// <summary>
/// Runs one load case in the benchmark process: a warmup phase, then the measured phase. Never throws: an engine
/// exception can take the whole BenchmarkDotNet run down, so failures are reported to the host instead.
/// </summary>
internal sealed class LoadEngine(EngineParameters parameters) : IEngine
{
    private static readonly RunResults NoResults = new([], OutlierMode.DontRemove, GcStats.Empty, ThreadingStats.Empty, exceptionFrequency: 0);
    private bool _workersAbandoned;

    public IHost Host => parameters.Host;

    public Job TargetJob => parameters.TargetJob;

    public long OperationsPerInvoke => parameters.OperationsPerInvoke;

    public Action? GlobalSetupAction => parameters.GlobalSetupAction;

    public Action? GlobalCleanupAction => parameters.GlobalCleanupAction;

    public Action<long> WorkloadAction => parameters.WorkloadActionNoUnroll;

    public Action<long> OverheadAction => parameters.OverheadActionNoUnroll;

    public IResolver Resolver => EngineParameters.DefaultResolver;

    public void WriteLine() => Host.WriteLine();

    public void WriteLine(string line) => Host.WriteLine(line);

    public Measurement RunIteration(IterationData data) =>
        throw new NotSupportedException("The load engine measures whole phases, not iterations.");

    public RunResults Run()
    {
        try
        {
            return Measure();
        }
        catch (Exception exception)
        {
            Host.SendError($"LoadDotNet: {exception.GetType().Name}: {exception.Message}");
            return NoResults;
        }
    }

    /// <summary>Runs [GlobalCleanup], unless a worker is still inside a call and would race it.</summary>
    public void Dispose()
    {
        if (_workersAbandoned)
        {
            Host.WriteLine("// LoadDotNet: [GlobalCleanup] skipped, a worker is still inside a call.");
            return;
        }
        GlobalCleanupAction?.Invoke();
    }

    private RunResults Measure()
    {
        if (!ProcessChannel.TryReadSettings(out var settings, out var problem))
        {
            Host.SendError($"LoadDotNet: {problem}");
            return NoResults;
        }
        if (IterationHooks.AreUsedBy(parameters))
        {
            Host.SendError($"LoadDotNet: this benchmark {IterationHooks.Problem}");
            return NoResults;
        }
        var workload = WorkloadBinder.Bind(parameters.WorkloadActionNoUnroll.Target!);
        Host.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"// LoadDotNet: {settings.Workers} workers, {settings.WarmupSeconds} s warmup, {settings.DurationSeconds} s measured"));
        return Warmup(workload, settings) ? MeasuredPhase(workload, settings.MeasuredProfile()) : NoResults;
    }

    /// <summary>Same load, discarded: tiers up the JIT and fills connection pools. False when a call hung.</summary>
    private bool Warmup(Workload workload, LoadTestSettings settings)
    {
        if (settings.WarmupProfile() is not { } warmup) return true;
        var result = new LoadPhase(workload, warmup).Run();
        return !Abandoned(result, "warmup");
    }

    private RunResults MeasuredPhase(Workload workload, LoadProfile profile)
    {
        var window = new MeasuredWindow(Host);
        var result = new LoadPhase(workload, profile, observer: window).Run();

        // The calls left out are the slowest ones: a partial result would look better than the truth.
        if (Abandoned(result, "measured phase")) return NoResults;
        ReportNoSuccess(result);
        ProcessChannel.WriteReport(LoadReport.From(result, OperationsPerInvoke));
        var operations = Math.Max(result.Operations * OperationsPerInvoke, 1);
        return new RunResults(Measurements.Of(result, OperationsPerInvoke), OutlierMode.DontRemove,
            parameters.MeasureExtraStats ? window.Gc(operations) : GcStats.Empty,
            parameters.MeasureExtraStats ? window.Threading(operations) : ThreadingStats.Empty,
            Measurements.ExceptionFrequency(result, OperationsPerInvoke));
    }

    /// <summary>
    /// Without a successful call there is no latency to report, so BenchmarkDotNet marks the case as failed; this
    /// says why instead of leaving an unexplained NA row.
    /// </summary>
    private void ReportNoSuccess(LoadPhaseResult result)
    {
        if (result.Operations > result.Errors) return;
        Host.SendError(result.Operations == 0
            ? "LoadDotNet: no call completed in the measured window."
            : string.Create(CultureInfo.InvariantCulture, $"LoadDotNet: all {result.Operations:N0} calls failed."));
    }

    private bool Abandoned(LoadPhaseResult result, string phase)
    {
        if (result.AbandonedWorkers == 0) return false;
        _workersAbandoned = true;
        Host.SendError(string.Create(CultureInfo.InvariantCulture,
            $"LoadDotNet: {result.AbandonedWorkers} workers were still inside a call when the {phase}'s drain timeout ran out; the case has no result."));
        return true;
    }
}
