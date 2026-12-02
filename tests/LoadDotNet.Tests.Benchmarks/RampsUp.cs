using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Four workers that start one after another over the first half of the window.</summary>
[LoadTest(Workers = 4, DurationSeconds = 1, WarmupSeconds = 0, RampUpSeconds = 0.5)]
public class RampsUp
{
    [Benchmark]
    public int Ramped() => 1;
}
