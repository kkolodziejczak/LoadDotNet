using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A load test that is not a mix, whose calls take two steps.</summary>
[LoadTest(Workers = 2, DurationSeconds = 0.3, WarmupSeconds = 0)]
public class TakesSteps
{
    [Benchmark]
    public async Task LogsInThenReads()
    {
        await Load.Step("log in", async () => await Task.Yield());
        await Load.Step("read", async () => await Task.Yield());
    }
}
