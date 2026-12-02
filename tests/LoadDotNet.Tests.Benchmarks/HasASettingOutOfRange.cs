using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A window of zero seconds: nothing could be measured.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0, WarmupSeconds = 0)]
public class HasASettingOutOfRange
{
    [Benchmark]
    public int NeverMeasured() => 1;
}
