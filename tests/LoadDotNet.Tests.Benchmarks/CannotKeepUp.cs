using System.Diagnostics;
using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>1,000 calls a second for one worker whose calls take 5 ms: most arrivals find the queue full.</summary>
[LoadTest(TargetRps = 1_000, Workers = 1, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class CannotKeepUp
{
    [Benchmark]
    public void TakesFiveMilliseconds()
    {
        var end = Stopwatch.GetTimestamp() + (Stopwatch.Frequency / 200);
        while (Stopwatch.GetTimestamp() < end) Thread.SpinWait(10);
    }
}
