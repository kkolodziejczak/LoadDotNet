using System.Diagnostics;
using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Each call busy-waits 1 ms, so its latency is known whatever the machine.</summary>
[LoadTest(Workers = 2, DurationSeconds = 1, WarmupSeconds = 0.2)]
public class KnownLatency
{
    [Benchmark]
    public void OneMillisecond()
    {
        var end = Stopwatch.GetTimestamp() + (Stopwatch.Frequency / 1_000);
        while (Stopwatch.GetTimestamp() < end) Thread.SpinWait(10);
    }
}
