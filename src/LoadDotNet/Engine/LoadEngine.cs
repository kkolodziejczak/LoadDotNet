using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using BenchmarkDotNet.Characteristics;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Reports;
using LoadDotNet.Binding;
using LoadDotNet.Configuration;
using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Reporting;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;
using LoadDotNet.Mixes;
using LoadDotNet.Transport;
using LoadDotNet.Validation;
using Perfolizer.Mathematics.OutlierDetection;

namespace LoadDotNet.Engine;

/// <summary>
/// Runs one load case in the benchmark process: a warmup phase, then the measured phase. Never throws: an engine
/// exception can take the whole BenchmarkDotNet run down, so failures are reported to the host instead.
/// </summary>
/// <param name="parameters">What BenchmarkDotNet hands every engine.</param>
/// <param name="globalSetupRan">Whether [GlobalSetup] ran; [GlobalCleanup] runs only after it.</param>
internal sealed class LoadEngine(EngineParameters parameters, bool globalSetupRan) : IEngine
{
    private static readonly RunResults NoResults = new([], OutlierMode.DontRemove, GcStats.Empty, ThreadingStats.Empty, exceptionFrequency: 0);

    /// <summary>The workers of the case once it started; null before.</summary>
    private WorkerStates? _workers;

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

    /// <summary>
    /// Runs [GlobalCleanup], unless a worker is still inside a call and would race it. A cleanup that throws is
    /// reported, as BenchmarkDotNet's own engine does, instead of crashing the benchmark process.
    /// </summary>
    public void Dispose()
    {
        if (!globalSetupRan) return;
        if (_workers?.MayBeInCalls == true)
        {
            Host.WriteLine("// LoadDotNet: [GlobalCleanup] skipped, a worker may still be inside a call.");
            return;
        }
        try
        {
            GlobalCleanupAction?.Invoke();
        }
        catch (Exception exception)
        {
            Host.SendError($"LoadDotNet: [GlobalCleanup] threw {exception.GetType().Name}: {exception.Message}");
        }
    }

    /// <summary>
    /// Whether the case can run, checked before any of the benchmark's own code runs: the factory skips [GlobalSetup]
    /// when it cannot, and the engine reports why.
    /// </summary>
    internal static bool CanRun(EngineParameters parameters, [NotNullWhen(true)] out LoadTestSettings? settings, [NotNullWhen(false)] out string? problem)
    {
        problem = !ProcessChannel.TryReadSettings(out settings, out var unreadable) ? unreadable
            : settings.Problems().FirstOrDefault() ?? BenchmarkProblem(parameters, settings);
        return problem is null;
    }

    /// <summary>Why the benchmark's own code cannot run under load, in its own terms; null when it can.</summary>
    private static string? BenchmarkProblem(EngineParameters parameters, LoadTestSettings settings)
    {
        var runnable = parameters.WorkloadActionNoUnroll.Target!;
        var problems = IterationHooks.AreUsedBy(parameters) ? [IterationHooks.Problem]
            : WorkerSetupMethod.Problems(runnable.GetType()).Concat(MixUsers.Problems(runnable.GetType(), () => BenchmarkMethod(runnable), settings.IsMix));
        return problems.Select(problem => $"this benchmark {problem}").FirstOrDefault();
    }

    /// <summary>The benchmark method, or null when it cannot be found: binding it then says why, inside the run.</summary>
    private static MethodInfo? BenchmarkMethod(object runnable)
    {
        try
        {
            return BenchmarkMethodLocator.Find(runnable);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Runs the case. The values the workers kept are disposed at the end, however it ends, unless a worker may still
    /// be inside a call that uses them.
    /// </summary>
    private RunResults Measure()
    {
        if (!CanRun(parameters, out var settings, out var problem))
        {
            Fail(problem);
            return NoResults;
        }
        var runnable = parameters.WorkloadActionNoUnroll.Target!;
        _workers = new WorkerStates(settings.Workers);
        var load = new LoadCase(Phases(runnable, settings, _workers), WorkerSetupMethod.Bind(runnable), _workers, settings);
        Host.WriteLine($"// LoadDotNet: {settings.Describe()}");
        try
        {
            return Warmup(load) ? MeasuredPhase(load) : NoResults;
        }
        finally
        {
            DisposeValues(load.Workers);
        }
    }

    /// <summary>How the case makes a phase: of its [Benchmark] method, or of its class's [User] methods for a mix.</summary>
    private static Func<LoadProfile, ILoadPhaseObserver?, LoadPhase> Phases(object runnable, LoadTestSettings settings, WorkerStates workers)
    {
        if (settings.IsMix)
        {
            var mix = MixBinder.Bind(runnable);
            return (profile, observer) => LoadPhase.Of(mix, profile, observer: observer, workers: workers);
        }
        var workload = WorkloadBinder.Bind(runnable);
        return (profile, observer) => new LoadPhase(workload, profile, observer: observer, workers: workers);
    }

    /// <summary>Reports why the case fails; BenchmarkDotNet then drops the case's numbers.</summary>
    private void Fail(string problem) => Host.SendError($"LoadDotNet: {problem}");

    /// <summary>Failures counted exactly, as setups and disposals are, so their sum is how many failed.</summary>
    private static string Describe(IReadOnlyList<ErrorCount> failures) =>
        LoadReport.DescribeReasons(failures, failures.Sum(failure => failure.Count));

    /// <summary>Same load, discarded: tiers up the JIT and fills connection pools. False when a setup failed or a call hung.</summary>
    private bool Warmup(LoadCase load) =>
        load.Settings.WarmupProfile() is not { } warmup
        || (Run(load, warmup, null) is { } result && !Abandoned(result, "warmup", load.Settings));

    /// <summary>
    /// Sets up the workers that are not set up yet, then runs a phase; null when a setup failed, so the case has no
    /// result. A phase that ends with abandoned workers, normally or with an exception, leaves calls running
    /// (<see cref="WorkerStates.MayBeInCalls"/>): from then on [GlobalCleanup] must not run, nor may kept values be
    /// disposed, or they would race them.
    /// </summary>
    private LoadPhaseResult? Run(LoadCase load, LoadProfile profile, ILoadPhaseObserver? observer) =>
        SetUp(load) ? load.Phase(profile, observer).Run() : null;

    /// <summary>Runs [WorkerSetup] for each worker not set up yet; a setup that failed fails the case.</summary>
    private bool SetUp(LoadCase load)
    {
        if (load.Setup is null) return true;
        var failures = load.Workers.SetUp(load.Setup);
        if (failures.Count == 0) return true;
        Fail($"[WorkerSetup] failed, so the case has no result: {Describe(failures)}");
        return false;
    }

    private RunResults MeasuredPhase(LoadCase load)
    {
        var window = new MeasuredWindow(Host);
        if (Run(load, load.Settings.MeasuredProfile(), window) is not { } result) return NoResults;

        // Logged before the checks and handed to the host after them, so a failed case still shows why its calls failed,
        // and a report that cannot be written still leaves the verdict in the log.
        var report = LoadReport.From(result, OperationsPerInvoke);
        Log(report);
        var failed = FailsTheCase(result, load.Settings);
        var handedOver = HandOver(report);
        return failed || !handedOver ? NoResults : Results(result, window);
    }

    /// <summary>
    /// Writes the report for the host, failed cases included. Without it the host has none of the load numbers, so a
    /// report that cannot be written fails the case.
    /// </summary>
    private bool HandOver(LoadReport report)
    {
        if (ProcessChannel.TryWriteReport(report, out var problem)) return true;
        Fail(problem);
        return false;
    }

    /// <summary>Reports why the measured phase fails the case: a stuck worker, no call that succeeded, or a broken limit.</summary>
    private bool FailsTheCase(LoadPhaseResult result, LoadTestSettings settings) =>
        Abandoned(result, "measured phase", settings) || NoSuccess(result) || BrokenLimits(result, settings);

    private RunResults Results(LoadPhaseResult result, MeasuredWindow window)
    {
        var operations = Math.Max(result.Operations * OperationsPerInvoke, 1);
        return new RunResults(Measurements.Of(result, OperationsPerInvoke), OutlierMode.DontRemove,
            parameters.MeasureExtraStats ? window.Gc(operations) : GcStats.Empty,
            parameters.MeasureExtraStats ? window.Threading(operations) : ThreadingStats.Empty,
            Measurements.ExceptionFrequency(result, OperationsPerInvoke));
    }

    /// <summary>
    /// Disposes what the workers kept, or says why it does not: a worker may still be inside a call, which may use any
    /// value, as it does for [GlobalCleanup]. A value that throws fails the case, as a [GlobalCleanup] that throws is
    /// reported.
    /// </summary>
    private void DisposeValues(WorkerStates workers)
    {
        if (workers.MayBeInCalls)
        {
            Host.WriteLine("// LoadDotNet: no WorkerLocal value is disposed: a worker may still be inside a call that uses them.");
            return;
        }
        if (workers.DisposeValues() is { Count: > 0 } failures) Fail($"disposing WorkerLocal values failed: {Describe(failures)}");
    }

    /// <summary>
    /// The numbers of the measured phase, why calls failed, and the steps table, logged even when a limit then fails the
    /// case. The table shows again after the summary when its config has LoadDotNet's diagnoser, which a joined summary
    /// takes from its first class only.
    /// </summary>
    private void Log(LoadReport report)
    {
        Host.WriteLine($"// LoadDotNet: {report.Describe()}");
        if (report.DescribeErrors() is { } errors) Host.WriteLine($"// LoadDotNet: errors: {errors}");
        if (report.Steps.Count > 0) Host.WriteLine("// LoadDotNet: steps:");
        foreach (var line in StepsTable.Lines(report.Steps)) Host.WriteLine($"// {line}");
    }

    /// <summary>
    /// The calls left out of a result with abandoned workers are the slowest ones: it would look better than the
    /// truth, so it fails the case unless the settings allow it. Either way [GlobalCleanup] would race the stuck call.
    /// </summary>
    private bool Abandoned(LoadPhaseResult result, string phase, LoadTestSettings settings)
    {
        if (result.AbandonedWorkers == 0) return false;
        var (workers, their) = result.AbandonedWorkers == 1 ? ("1 worker was", "its") : ($"{result.AbandonedWorkers:N0} workers were", "their");
        var stuck = $"{workers} still inside a call when the {phase}'s drain timeout ran out";
        if (settings.AllowAbandonedWorkers)
        {
            Host.WriteLine($"// LoadDotNet: {stuck}; {their} calls are left out (AllowAbandonedWorkers = true).");
            return false;
        }
        Fail($"{stuck}; the case has no result. Set AllowAbandonedWorkers = true to report the calls that finished.");
        return true;
    }

    /// <summary>
    /// Without a successful call there is no latency to report, so the case fails whatever the limits allow; this
    /// says why instead of leaving an unexplained NA row. True when no call succeeded.
    /// </summary>
    private bool NoSuccess(LoadPhaseResult result)
    {
        if (result.Operations > result.Errors) return false;
        Fail(result.Operations == 0
            ? "no call completed in the measured window."
            : string.Create(CultureInfo.InvariantCulture, $"all {result.Operations:N0} calls failed. Most often: {result.ErrorReasons[0]}"));
        return true;
    }

    /// <summary>Reports every limit the measured window broke; true when there was one.</summary>
    private bool BrokenLimits(LoadPhaseResult result, LoadTestSettings settings)
    {
        var broken = settings.Thresholds()
            .Select(limit => (Violation: limit.Threshold.Check(result, OperationsPerInvoke), limit.Setting))
            .Where(limit => limit.Violation is not null)
            .ToArray();
        foreach (var (violation, setting) in broken) Fail($"{violation} ({setting})");
        return broken.Length > 0;
    }

    /// <summary>What one case runs: its phases, its worker setup if it has one, its workers' states, and its settings.</summary>
    private sealed record LoadCase(Func<LoadProfile, ILoadPhaseObserver?, LoadPhase> Phase, Workload? Setup, WorkerStates Workers, LoadTestSettings Settings);
}
