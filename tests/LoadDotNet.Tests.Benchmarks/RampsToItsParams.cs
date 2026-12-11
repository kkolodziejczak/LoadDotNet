using BenchmarkDotNet.Attributes;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A worker shape built from a [Params] value, so it can run only with the case's params set.</summary>
[LoadTest(Shape = nameof(Ramp), WarmupSeconds = 0)]
public class RampsToItsParams
{
    [Params(2)]
    public int Users { get; set; }

    public LoadShape Ramp => LoadShape.Workers().RampTo(Users, TimeSpan.FromSeconds(0.1)).Hold(TimeSpan.FromSeconds(0.2));

    [Benchmark]
    public int Climbed() => 1;
}
