using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A service that is down: every call throws.</summary>
[LoadTest(Workers = 2, DurationSeconds = 1, WarmupSeconds = 0.2)]
public class AllCallsFail
{
    [Benchmark]
    public void Refused() => throw new InvalidOperationException("Connection refused.");
}
