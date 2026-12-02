using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>1,000 fast calls a second; the queue has room for all of them, so none can be dropped.</summary>
[LoadTest(TargetRps = 1_000, MaxQueue = 1_000, Workers = 4, DurationSeconds = 1, WarmupSeconds = 0)]
public class ArrivesAtARate
{
    [Benchmark]
    public int Paced() => 1;
}
