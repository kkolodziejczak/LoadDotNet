using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Launch-variance analysis makes BenchmarkDotNet start at least two processes per job, load jobs included.</summary>
[Config(typeof(LaunchVariance))]
[LoadTest(Workers = 1, DurationSeconds = 0.2, WarmupSeconds = 0)]
public class AnalyzesLaunchVariance
{
    [Benchmark]
    public int InSeveralProcesses() => 1;

    private sealed class LaunchVariance : ManualConfig
    {
        public LaunchVariance() => AddJob(Job.Default.WithAnalyzeLaunchVariance(true).AsMutator());
    }
}
