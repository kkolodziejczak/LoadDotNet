using BenchmarkDotNet.Attributes;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Calls at 200 a second, then a ramp to 400 a second, as a shape an instance method gives.</summary>
[LoadTest(Shape = nameof(Waves), Workers = 4, WarmupSeconds = 0.1)]
public class ArrivesInWaves
{
    public LoadShape Waves() =>
        LoadShape.Rate(200).Hold(TimeSpan.FromSeconds(0.3)).RampTo(400, TimeSpan.FromSeconds(0.2)).Hold(TimeSpan.FromSeconds(0.3));

    [Benchmark]
    public int Waved() => 1;
}
