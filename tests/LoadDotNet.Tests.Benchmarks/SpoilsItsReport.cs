using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>
/// Passes, then [GlobalCleanup] overwrites the report the case wrote for the host, as a crash halfway through writing it
/// would leave it: the host cannot read it, and must say so.
/// </summary>
[LoadTest(Workers = 1, DurationSeconds = 0.2, WarmupSeconds = 0)]
public class SpoilsItsReport
{
    [Benchmark]
    public void PassesThenSpoilsItsReport()
    {
    }

    [GlobalCleanup]
    public void SpoilTheReport() => File.WriteAllText(Environment.GetEnvironmentVariable("LOADDOTNET_RESULT_FILE")!, "{ \"Version\": ");
}
