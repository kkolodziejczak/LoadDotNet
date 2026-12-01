using System.Diagnostics;
using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>
/// Calls take 0.1 ms in the first second and 10 ms in the second: about 10,000 fast calls and 100 slow ones, so the
/// mean latency of a call is about 0.2 ms, while the mean of the two per-second means would be about 5 ms.
/// </summary>
[LoadTest(Workers = 1, DurationSeconds = 2, WarmupSeconds = 0)]
public class ChangingLatency
{
    private long _firstCall;

    [Benchmark]
    public void FastThenSlow()
    {
        var now = Stopwatch.GetTimestamp();
        if (_firstCall == 0) _firstCall = now;
        var cost = now - _firstCall < Stopwatch.Frequency ? Stopwatch.Frequency / 10_000 : Stopwatch.Frequency / 100;
        while (Stopwatch.GetTimestamp() < now + cost) Thread.SpinWait(10);
    }
}
