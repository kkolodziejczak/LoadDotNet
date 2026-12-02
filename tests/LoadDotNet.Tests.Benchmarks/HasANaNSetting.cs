using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A limit that is not a number: it must be reported, not crash the host while the settings travel as JSON.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.2, WarmupSeconds = 0, MaxP99Milliseconds = double.NaN, MaxP90Milliseconds = 0.00001)]
public class HasANaNSetting
{
    [Benchmark]
    public int NotANumber() => 1;
}
