using System.Diagnostics;
using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Each call busy-waits 1 ms; the profile allows a p99 of 0.5 ms.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.5, WarmupSeconds = 0, MaxP99Milliseconds = 0.5)]
public class SlowerThanItsLimit
{
    [Benchmark]
    public void TakesOneMillisecond()
    {
        var end = Stopwatch.GetTimestamp() + (Stopwatch.Frequency / 1_000);
        while (Stopwatch.GetTimestamp() < end) Thread.SpinWait(10);
    }
}
