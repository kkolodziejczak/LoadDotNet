using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using LoadDotNet.Tests.Benchmarks;

[assembly: AssemblyFixture(typeof(LoadDotNet.Tests.BenchmarkRun))]

namespace LoadDotNet.Tests;

/// <summary>
/// One real BenchmarkDotNet run of every benchmark class in LoadDotNet.Tests.Benchmarks, out of process as users
/// run it. Its joined summary takes its config from the first class, a mix, so it has LoadDotNet's diagnoser and
/// exporter, as a per-class summary of a class with [LoadTest] or [LoadMix] does. Shared by all tests: building and starting benchmark processes is the slow part.
/// </summary>
public sealed class BenchmarkRun : IDisposable
{
    private readonly string _artifacts = Path.Combine(Path.GetTempPath(), $"loaddotnet-tests-{Guid.NewGuid():N}");
    private readonly AccumulationLogger _log = new();

    public BenchmarkRun()
    {
        var resultFilesBefore = ResultFiles();
        var config = ManualConfig.CreateEmpty()
            .AddLogger(_log)
            .AddColumnProvider(DefaultColumnProviders.Instance)
            .WithArtifactsPath(_artifacts)
            .WithOptions(ConfigOptions.DisableOptimizationsValidator | ConfigOptions.JoinSummary);
        Summary = BenchmarkRunner.Run([typeof(VisitsAShop), typeof(MicroAndLoad), typeof(BenchmarkShapes), typeof(FailsEveryOtherCall), typeof(FailsWithoutThrowing), typeof(KeepsStatePerWorker), typeof(FailsToSetUp), typeof(HasABrokenWorkerSetup), typeof(HasAnAsyncVoidWorkerSetup), typeof(OverridesItsSetupWithAsyncVoid), typeof(HasAStaticWorkerSetup), typeof(HasAPrivateWorkerSetup), typeof(HasAGenericWorkerSetup), typeof(HasAWorkerSetupThatReturnsAValue), typeof(HasTwoWorkerSetups), typeof(SlowToSetUp), typeof(FailsAfterSetUp), typeof(HangsWhileOthersFail), typeof(InterruptsTheEngine), typeof(FailsToDisposeItsValues), typeof(SpoilsItsReport), typeof(LosesItsReport), typeof(CannotWriteItsReport), typeof(KnownLatency), typeof(AllCallsFail), typeof(ChangingLatency), typeof(FailsAfterAwait), typeof(HangsInACall), typeof(UsesIterationSetup), typeof(SlowerThanItsLimit), typeof(FailsOnceInAWhile), typeof(HasASettingOutOfRange), typeof(HangsButMayBeAbandoned), typeof(RampsUp), typeof(ArrivesAtARate), typeof(CannotKeepUp), typeof(HasANaNSetting), typeof(AnalyzesLaunchVariance), typeof(CleanupThrows), typeof(TakesSteps), typeof(HasASyncUser), typeof(HasNoUser), typeof(TargetsAUserWithASetup), typeof(HasAUserOutsideAMix), typeof(HasALoneUser), typeof(HasAStaticUser), typeof(NamesItsMixNotInAMix), typeof(CountsOperationsInAVisit), typeof(FollowsAShape), typeof(ArrivesInWaves), typeof(HasBadShapes), typeof(RampsToItsParams)], config).Single();
        LeftoverResultFiles = ResultFiles().Except(resultFilesBefore).ToArray();
    }

    /// <summary>LoadDotNet result files the run created in the temp folder and did not delete.</summary>
    public IReadOnlyList<string> LeftoverResultFiles { get; }

    public Summary Summary { get; }

    /// <summary>BenchmarkDotNet's console output, for failure messages.</summary>
    public string Log => _log.GetLog();

    public BenchmarkReport Load(string method) => Report(method, job => job.StartsWith("Load-", StringComparison.Ordinal));

    /// <summary>What the summary table shows in the Top error column for a method's load row.</summary>
    public string TopError(string method) => TopError(Load(method));

    /// <summary>What the summary table shows in the Top error column for a report's row.</summary>
    public string TopError(BenchmarkReport report)
    {
        var table = Summary.Table;
        var column = Array.IndexOf(table.FullHeader, "Top error");
        Assert.True(column >= 0, $"No Top error column.{Environment.NewLine}{Log}");
        return table.FullContent[Summary.Reports.ToList().IndexOf(report)][column];
    }

    /// <summary>The report of a mix: the one case of its class under a mix job.</summary>
    public BenchmarkReport Mix(string type) =>
        Summary.Reports.SingleOrDefault(report => report.BenchmarkCase.Descriptor.Type.Name == type && report.BenchmarkCase.Job.ResolvedId.StartsWith("Mix-", StringComparison.Ordinal))
        ?? throw new InvalidOperationException($"No single mix report for {type}. BenchmarkDotNet output:{Environment.NewLine}{Log}");

    /// <summary>The steps file the run wrote next to BenchmarkDotNet's reports.</summary>
    public string[] StepsFile() => File.ReadAllLines(Path.Combine(Summary.ResultsDirectoryPath, $"{Summary.Title}-report-steps.csv"));

    /// <summary>The timeline file the run wrote next to BenchmarkDotNet's reports.</summary>
    public string[] TimelineFile() => File.ReadAllLines(Path.Combine(Summary.ResultsDirectoryPath, $"{Summary.Title}-report-timeline.csv"));

    public BenchmarkReport Micro(string method) => Report(method, job => !job.StartsWith("Load-", StringComparison.Ordinal));

    public void Dispose()
    {
        if (Directory.Exists(_artifacts)) Directory.Delete(_artifacts, recursive: true);
    }

    private static string[] ResultFiles() => Directory.GetFileSystemEntries(Path.GetTempPath(), "loaddotnet-*.json");

    private BenchmarkReport Report(string method, Func<string, bool> job) =>
        Summary.Reports.SingleOrDefault(report => report.BenchmarkCase.Descriptor.WorkloadMethod.Name == method && job(report.BenchmarkCase.Job.ResolvedId))
        ?? throw new InvalidOperationException($"No report for {method}. BenchmarkDotNet output:{Environment.NewLine}{Log}");
}
