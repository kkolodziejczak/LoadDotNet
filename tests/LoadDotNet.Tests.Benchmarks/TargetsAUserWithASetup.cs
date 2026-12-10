using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A mix with a [GlobalSetup] for one of its user types alone, which a mix cannot run.</summary>
[LoadMix(Workers = 1, DurationSeconds = 0.1, WarmupSeconds = 0)]
public class TargetsAUserWithASetup
{
    private bool _setUp;

    [GlobalSetup(Target = nameof(Buys))]
    public void SetUpBuyers() => _setUp = true;

    [User]
    public Task Reads() => Task.CompletedTask;

    [User]
    public Task Buys() => _setUp ? Task.CompletedTask : throw new InvalidOperationException("Buyers were not set up.");
}
