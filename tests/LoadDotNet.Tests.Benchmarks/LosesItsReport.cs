using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Passes, then [GlobalCleanup] deletes the report the case wrote for the host: the host must say it was lost.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.2, WarmupSeconds = 0)]
public class LosesItsReport
{
    [Benchmark]
    public void PassesThenLosesItsReport()
    {
    }

    [GlobalCleanup]
    public void LoseTheReport() => File.Delete(Environment.GetEnvironmentVariable("LOADDOTNET_RESULT_FILE")!);
}
