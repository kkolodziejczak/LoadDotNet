using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Every second call throws, across all workers.</summary>
[LoadTest(Workers = 2, DurationSeconds = 1, WarmupSeconds = 0.2, MaxErrorRatio = 1)]
public class FailsEveryOtherCall
{
    private long _calls;

    [Benchmark]
    public void Call()
    {
        if (Interlocked.Increment(ref _calls) % 2 == 0) throw new InvalidOperationException("Planned failure.");
    }
}
