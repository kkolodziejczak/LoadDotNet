using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Every second call fails after it awaited: only a binder that awaits the task sees the failure.</summary>
[LoadTest(Workers = 2, DurationSeconds = 1, WarmupSeconds = 0.2, MaxErrorRatio = 1)]
public class FailsAfterAwait
{
    private long _calls;

    [Benchmark]
    public async Task<int> FailsLater()
    {
        await Task.Yield();
        return Interlocked.Increment(ref _calls) % 2 == 0 ? throw new InvalidOperationException("Planned failure.") : 1;
    }
}
