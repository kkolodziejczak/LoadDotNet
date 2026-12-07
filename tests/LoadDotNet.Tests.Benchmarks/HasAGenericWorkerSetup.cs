using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A generic [WorkerSetup] method, which no worker could choose a type for.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class HasAGenericWorkerSetup
{
    [WorkerSetup]
    public void LogIn<T>() => _ = typeof(T);

    [Benchmark]
    public void CallsWithAGenericSetup()
    {
    }
}
