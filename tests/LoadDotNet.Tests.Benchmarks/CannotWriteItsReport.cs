using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A folder stands where the report must go, so the case cannot hand its report to the host, and fails.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.2, WarmupSeconds = 0)]
public class CannotWriteItsReport
{
    private static string ReportFile => Environment.GetEnvironmentVariable("LOADDOTNET_RESULT_FILE")!;

    [GlobalSetup]
    public void BlockTheReport() => Directory.CreateDirectory(ReportFile);

    [Benchmark]
    public void PassesButCannotReport()
    {
    }

    [GlobalCleanup]
    public void UnblockTheReport() => Directory.Delete(ReportFile);
}
