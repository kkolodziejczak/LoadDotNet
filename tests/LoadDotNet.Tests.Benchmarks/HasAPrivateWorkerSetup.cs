using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A private [WorkerSetup] method.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class HasAPrivateWorkerSetup
{
    [WorkerSetup]
    private void LogIn() => _ = this;

    [Benchmark]
    public void CallsWithAPrivateSetup()
    {
    }
}
