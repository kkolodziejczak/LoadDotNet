using System.Reflection;
using BenchmarkDotNet.Environments;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Validators;
using LoadDotNet.Binding;
using LoadDotNet.Configuration;
using LoadDotNet.Engine;
using LoadDotNet.Mixes;

namespace LoadDotNet.Validation;

/// <summary>
/// Setups a load job cannot run in, reported before anything runs. Rules about one case are not critical errors, so
/// the rest of the run (micro-benchmarks, other load cases) goes ahead; the case itself then fails with the same
/// reason. A new rule is one new entry in <see cref="Rules"/>.
/// </summary>
internal static class LoadCaseRules
{
    private static Func<BenchmarkCase, LoadTestSettings, IEnumerable<string>>[] Rules =>
    [
        (benchmarkCase, _) => Problem(benchmarkCase.Job.HasValue(InfrastructureMode.ToolchainCharacteristic) && benchmarkCase.Job.Infrastructure.Toolchain.IsInProcess,
            "runs in-process, which LoadDotNet does not support on BenchmarkDotNet 0.15; remove --inProcess or the in-process toolchain for load jobs."),
        (benchmarkCase, _) => Problem(Launches(benchmarkCase.Job) != 1,
            "runs in more than one process (--launchCount, [ProcessCount] or launch-variance analysis); a load job runs in one."),
        (benchmarkCase, _) => Problem(benchmarkCase.Descriptor.IterationSetupMethod is not null || benchmarkCase.Descriptor.IterationCleanupMethod is not null,
            IterationHooks.Problem),
        (benchmarkCase, _) => WorkerSetupMethod.Problems(benchmarkCase.Descriptor.Type),
        (benchmarkCase, settings) => MixUsers.Problems(benchmarkCase.Descriptor.Type, settings.IsMix),
        (benchmarkCase, settings) => ShapeSource.Problems(benchmarkCase.Descriptor.Type, () => WithParams(benchmarkCase), settings),
        (_, settings) => settings.Problems().Select(problem => $"has a [{(settings.IsMix ? "LoadMix" : "LoadTest")}] setting out of range: {problem}"),
    ];

    public static IEnumerable<ValidationError> Check(IEnumerable<BenchmarkCase> benchmarks)
    {
        var loadCases = benchmarks
            .Select(benchmarkCase => (Case: benchmarkCase, Settings: LoadEngineFactory.SettingsOf(benchmarkCase.Job)))
            .Where(loadCase => loadCase.Settings is not null)
            .Select(loadCase => (loadCase.Case, Settings: loadCase.Settings!))
            .ToArray();
        return loadCases
            .SelectMany(loadCase => Rules.SelectMany(rule => rule(loadCase.Case, loadCase.Settings)).Select(problem => Error(loadCase.Case, problem)))
            .Concat(SameNameDifferentSettings(loadCases))
            .Concat(ExtraRunDiagnosers(loadCases));
    }

    private static IEnumerable<string> Problem(bool broken, string problem) => broken ? [problem] : [];

    /// <summary>
    /// A new instance of the case's class with the case's [Params] set, static ones included, as the run sets them
    /// before it reads the profile's shape.
    /// </summary>
    private static object WithParams(BenchmarkCase benchmarkCase)
    {
        var type = benchmarkCase.Descriptor.Type;
        var instance = Activator.CreateInstance(type)!;
        foreach (var parameter in benchmarkCase.Parameters.Items.Where(parameter => !parameter.IsArgument))
        {
            var owner = parameter.IsStatic ? null : instance;
            if (type.GetProperty(parameter.Name, ParamsMembers) is { } property) property.SetValue(owner, parameter.Value);
            else type.GetField(parameter.Name, ParamsMembers)?.SetValue(owner, parameter.Value);
        }
        return instance;
    }

    private const BindingFlags ParamsMembers = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;

    /// <summary>How many processes BenchmarkDotNet 0.15 starts for a job: its launch count, else 2 with launch-variance analysis.</summary>
    private static int Launches(Job job) =>
        job.HasValue(RunMode.LaunchCountCharacteristic) ? Math.Max(1, job.Run.LaunchCount) // BenchmarkDotNet runs 0 as 1
        : job.ResolveValue(AccuracyMode.AnalyzeLaunchVarianceCharacteristic, EnvironmentResolver.Instance) ? 2
        : 1;

    private static ValidationError Error(BenchmarkCase benchmarkCase, string problem) =>
        new(isCritical: false, $"LoadDotNet: {benchmarkCase.DisplayInfo} {problem}", benchmarkCase);

    /// <summary>
    /// Diagnosers that need an extra run of the benchmark (profilers such as [EventPipeProfiler]) get it in a process
    /// started without LoadDotNet's diagnoser, so the load engine has no settings there and the profiler no data, while
    /// the case still reports success. Critical: the combination cannot work, and nothing after the run would say so.
    /// </summary>
    private static IEnumerable<ValidationError> ExtraRunDiagnosers((BenchmarkCase Case, LoadTestSettings Settings)[] loadCases) =>
        loadCases
            .Select(loadCase => (loadCase.Case, Diagnosers: loadCase.Case.Config.GetDiagnosers()
                .Where(diagnoser => diagnoser.GetRunMode(loadCase.Case) == BenchmarkDotNet.Diagnosers.RunMode.ExtraRun)
                .Select(diagnoser => diagnoser.GetType().Name)
                .ToArray()))
            .Where(loadCase => loadCase.Diagnosers.Length > 0)
            .Select(loadCase => new ValidationError(isCritical: true,
                $"LoadDotNet: {loadCase.Case.DisplayInfo} uses {string.Join(", ", loadCase.Diagnosers)}, which needs an extra run of the benchmark; load jobs do not support that. Profile the load job without an extra run, or move the profiler to a micro-benchmark job.",
                loadCase.Case));

    /// <summary>
    /// Two profiles of one method with the same job name but different settings would show as two rows nobody can
    /// tell apart. Critical: which one is which cannot be fixed after the run.
    /// </summary>
    private static IEnumerable<ValidationError> SameNameDifferentSettings((BenchmarkCase Case, LoadTestSettings Settings)[] loadCases) =>
        loadCases
            .GroupBy(loadCase => (loadCase.Case.Descriptor, loadCase.Case.Parameters.DisplayInfo, loadCase.Case.Job.ResolvedId),
                loadCase => loadCase.Settings)
            .Select(sameName => (Case: sameName.Key, Settings: sameName.Distinct().ToArray()))
            .Where(sameName => sameName.Settings.Length > 1)
            .Select(sameName => new ValidationError(isCritical: true,
                $"LoadDotNet: {sameName.Case.Descriptor.DisplayInfo} has [LoadTest] profiles named {sameName.Case.ResolvedId} with different settings " +
                $"({string.Join("; ", sameName.Settings.Select(settings => settings.Describe()))}); give each one its own Name."));
}
