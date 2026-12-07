using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A service that answers every second call with an error status, which the call reports without throwing.</summary>
[LoadTest(Workers = 2, DurationSeconds = 1, WarmupSeconds = 0.2, MaxErrorRatio = 1)]
public class FailsWithoutThrowing
{
    private long _calls;

    [Benchmark]
    public async Task AnswersWithAnErrorStatus()
    {
        await Task.Yield();
        if (Interlocked.Increment(ref _calls) % 2 == 0) Load.Fail("HTTP 503");
    }
}
