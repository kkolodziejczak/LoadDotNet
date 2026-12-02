using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Diagnosers;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A profiler that runs the benchmark once more on its own. Run on its own: the combination stops the run.</summary>
[EventPipeProfiler(EventPipeProfile.CpuSampling)]
[LoadTest(Workers = 1, DurationSeconds = 0.1, WarmupSeconds = 0)]
public class ProfiledUnderLoad
{
    [Benchmark]
    public int Call() => 1;
}
