using BenchmarkDotNet.Attributes;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Shapes that cannot run, each its own profile of one method.</summary>
[LoadTest(Shape = "Missing", WarmupSeconds = 0)]
[LoadTest(Shape = nameof(NotAShape), WarmupSeconds = 0)]
[LoadTest(Shape = nameof(Ramp), Workers = 3, WarmupSeconds = 0)]
[LoadTest(Shape = nameof(Ramp), DurationSeconds = 5, WarmupSeconds = 0)]
[LoadTest(Shape = nameof(Endless), WarmupSeconds = 0)]
[LoadTest(Shape = nameof(Crowd), WarmupSeconds = 500)]
public class HasBadShapes
{
    public static int NotAShape => 42;

    public static LoadShape Ramp => LoadShape.Workers().RampTo(2, TimeSpan.FromSeconds(0.1));

    public static LoadShape Endless => LoadShape.Workers(1).Hold(TimeSpan.MaxValue).Hold(TimeSpan.FromSeconds(1));

    /// <summary>Small enough on its own; with 500 s of warmup at its peak, over the 1 GiB the timelines may take.</summary>
    public static LoadShape Crowd => LoadShape.Workers().RampTo(LoadShape.MaxWorkers, TimeSpan.FromSeconds(0.1));

    [Benchmark]
    public int Shaped() => 1;
}
