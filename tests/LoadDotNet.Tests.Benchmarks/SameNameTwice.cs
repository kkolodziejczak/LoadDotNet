using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Two profiles share a name but not their settings. Run on its own: the mistake stops the whole run.</summary>
[LoadTest(Name = "Load-Smoke", Workers = 1, DurationSeconds = 0.1, WarmupSeconds = 0)]
[LoadTest(Name = "Load-Smoke", Workers = 2, DurationSeconds = 0.1, WarmupSeconds = 0)]
public class SameNameTwice
{
    [Benchmark]
    public int Call() => 1;
}
