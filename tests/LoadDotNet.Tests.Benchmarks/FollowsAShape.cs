using BenchmarkDotNet.Attributes;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Two workers ramped up, held and ramped down, as a shape a static property gives.</summary>
[LoadTest(Shape = nameof(UpHoldDown), WarmupSeconds = 0)]
public class FollowsAShape
{
    public static LoadShape UpHoldDown =>
        LoadShape.Workers().RampTo(2, TimeSpan.FromSeconds(0.2)).Hold(TimeSpan.FromSeconds(0.4)).RampTo(0, TimeSpan.FromSeconds(0.2));

    [Benchmark]
    public int Shaped() => 1;
}
