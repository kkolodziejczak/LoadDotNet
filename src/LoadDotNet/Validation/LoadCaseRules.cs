using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Validators;

namespace LoadDotNet.Validation;

/// <summary>
/// Setups a load job cannot run in, reported before anything runs. They are not critical errors, so the rest of
/// the run (micro-benchmarks, other load cases) goes ahead; the case itself then fails with the same reason.
/// A new rule is one new entry here.
/// </summary>
internal static class LoadCaseRules
{
    private static LoadCaseRule[] Rules =>
    [
        new(benchmarkCase => benchmarkCase.Job.HasValue(InfrastructureMode.ToolchainCharacteristic) && benchmarkCase.Job.Infrastructure.Toolchain.IsInProcess,
            "runs in-process, which LoadDotNet does not support on BenchmarkDotNet 0.15; remove --inProcess or the in-process toolchain for load jobs."),
        new(benchmarkCase => benchmarkCase.Job.HasValue(RunMode.LaunchCountCharacteristic) && benchmarkCase.Job.Run.LaunchCount != 1,
            "has more than one launch (--launchCount or [ProcessCount]); a load job runs in one process."),
        new(benchmarkCase => benchmarkCase.Descriptor.IterationSetupMethod is not null || benchmarkCase.Descriptor.IterationCleanupMethod is not null,
            IterationHooks.Problem),
    ];

    public static IEnumerable<ValidationError> Check(IEnumerable<BenchmarkCase> loadCases) =>
        loadCases.SelectMany(benchmarkCase => Rules
            .Where(rule => rule.IsBrokenBy(benchmarkCase))
            .Select(rule => new ValidationError(isCritical: false, $"LoadDotNet: {benchmarkCase.DisplayInfo} {rule.Problem}", benchmarkCase)));

    private sealed record LoadCaseRule(Func<BenchmarkCase, bool> IsBrokenBy, string Problem);
}
