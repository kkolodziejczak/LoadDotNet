using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>One call in a thousand throws, and the profile keeps the default: no failed call allowed.</summary>
[LoadTest(Workers = 2, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class FailsOnceInAWhile
{
    private long _calls;

    [Benchmark]
    public void MostlyWorks()
    {
        if (Interlocked.Increment(ref _calls) % 1_000 == 0) throw new InvalidOperationException("Planned failure.");
    }
}
