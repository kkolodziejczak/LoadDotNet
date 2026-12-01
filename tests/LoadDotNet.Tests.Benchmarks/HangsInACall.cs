using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>One of the two workers never comes back from its first call.</summary>
[LoadTest(Workers = 2, DurationSeconds = 1, WarmupSeconds = 0, DrainTimeoutSeconds = 0.5)]
public class HangsInACall
{
    private int _hung;

    [Benchmark]
    public void HangsOnce()
    {
        if (Interlocked.Exchange(ref _hung, 1) == 0) Thread.Sleep(Timeout.Infinite);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
    }
}
