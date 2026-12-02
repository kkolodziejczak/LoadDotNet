using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>[GlobalCleanup] throws after the load case has reported its results.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.2, WarmupSeconds = 0)]
public class CleanupThrows
{
    [Benchmark]
    public int CleanedUpBadly() => 1;

    [GlobalCleanup]
    public void Cleanup() => throw new InvalidOperationException("Cleanup failed.");
}
