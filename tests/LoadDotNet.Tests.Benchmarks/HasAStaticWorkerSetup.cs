using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A static [WorkerSetup] method, which has no benchmark instance to set up.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class HasAStaticWorkerSetup
{
    [WorkerSetup]
    public static void LogIn()
    {
    }

    [Benchmark]
    public void CallsWithAStaticSetup()
    {
    }
}
