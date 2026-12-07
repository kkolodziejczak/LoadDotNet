using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A [WorkerSetup] method that takes a parameter, which no worker could pass.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class HasABrokenWorkerSetup
{
    [WorkerSetup]
    public void LogIn(string user) => ArgumentNullException.ThrowIfNull(user);

    [Benchmark]
    public void CallsWithABrokenSetup()
    {
    }
}
