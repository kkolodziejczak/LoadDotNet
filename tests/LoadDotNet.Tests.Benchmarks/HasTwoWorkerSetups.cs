using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Two [WorkerSetup] methods, of which a worker could run only one.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class HasTwoWorkerSetups
{
    [WorkerSetup]
    public void LogIn()
    {
    }

    [WorkerSetup]
    public void LoadCart()
    {
    }

    [Benchmark]
    public void CallsWithTwoSetups()
    {
    }
}
