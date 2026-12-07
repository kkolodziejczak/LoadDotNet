using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A login that takes 300 ms and calls that take none: the login is never timed, so p99 stays far below it.</summary>
[LoadTest(Workers = 2, DurationSeconds = 0.3, WarmupSeconds = 0, MaxP99Milliseconds = 100)]
public class SlowToSetUp
{
    [WorkerSetup]
    public void LogInSlowly()
    {
        using var never = new ManualResetEventSlim();
        never.Wait(TimeSpan.FromMilliseconds(300));
        Console.WriteLine("// SlowToSetUp: a worker logged in.");
    }

    [Benchmark]
    public void CallsAfterASlowLogin()
    {
    }
}
