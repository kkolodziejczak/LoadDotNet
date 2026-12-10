using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A mix with no [User] method, only a [Benchmark] one, which a mix does not run.</summary>
[LoadMix(Workers = 1, DurationSeconds = 0.1, WarmupSeconds = 0)]
public class HasNoUser
{
    [Benchmark]
    public void NotAUser()
    {
    }
}
