using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>One of the two workers never comes back from its first call, and the profile allows that.</summary>
[LoadTest(Workers = 2, DurationSeconds = 0.5, WarmupSeconds = 0, DrainTimeoutSeconds = 0.2, AllowAbandonedWorkers = true)]
public class HangsButMayBeAbandoned
{
    private int _hung;

    [Benchmark]
    public void HangsOnceAllowed()
    {
        if (Interlocked.Exchange(ref _hung, 1) == 0) Thread.Sleep(Timeout.Infinite);
    }
}
