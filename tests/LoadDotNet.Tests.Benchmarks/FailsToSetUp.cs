using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Workers whose login is refused: the case fails before its first call.</summary>
[LoadTest(Workers = 2, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class FailsToSetUp
{
    [WorkerSetup]
    public void LogIn() => throw new InvalidOperationException("Login refused.");

    [Benchmark]
    public void NeverCalled()
    {
    }
}
