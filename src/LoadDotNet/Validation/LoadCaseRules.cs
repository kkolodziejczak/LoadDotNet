using BenchmarkDotNet.Environments;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Validators;
using LoadDotNet.Configuration;
using LoadDotNet.Engine;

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
        (_, settings) => settings.Problems().Select(problem => $"has a [LoadTest] setting out of range: {problem}"),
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
            .Concat(SameNameDifferentSettings(loadCases));
    }

    private static IEnumerable<string> Problem(bool broken, string problem) => broken ? [problem] : [];

    /// <summary>How many processes BenchmarkDotNet 0.15 starts for a job: its launch count, else 2 with launch-variance analysis.</summary>
    private static int Launches(Job job) =>
        job.HasValue(RunMode.LaunchCountCharacteristic) ? job.Run.LaunchCount
        : job.ResolveValue(AccuracyMode.AnalyzeLaunchVarianceCharacteristic, EnvironmentResolver.Instance) ? 2
        : 1;

    private static ValidationError Error(BenchmarkCase benchmarkCase, string problem) =>
        new(isCritical: false, $"LoadDotNet: {benchmarkCase.DisplayInfo} {problem}", benchmarkCase);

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
