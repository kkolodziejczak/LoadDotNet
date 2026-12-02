using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A fast call under generous limits. Run on its own: a run where everything passes.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.2, WarmupSeconds = 0, MaxP99Milliseconds = 1_000, MinOpsPerSecond = 1)]
public class StaysWithinItsLimits
{
    [Benchmark]
    public int Call() => 1;
}
