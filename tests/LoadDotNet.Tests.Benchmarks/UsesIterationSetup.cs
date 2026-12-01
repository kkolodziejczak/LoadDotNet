using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>[IterationSetup] has no meaning under concurrent load.</summary>
[LoadTest(Workers = 2, DurationSeconds = 1, WarmupSeconds = 0)]
public class UsesIterationSetup
{
    private bool _ready;

    [IterationSetup]
    public void Prepare() => _ready = true;

    [Benchmark]
    public bool NeedsIterationSetup() => _ready;
}
