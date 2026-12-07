using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A [WorkerSetup] method that returns a value, which nothing would read.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class HasAWorkerSetupThatReturnsAValue
{
    [WorkerSetup]
    public int LogIn() => 42;

    [Benchmark]
    public void CallsWithASetupThatReturnsAValue()
    {
    }
}
