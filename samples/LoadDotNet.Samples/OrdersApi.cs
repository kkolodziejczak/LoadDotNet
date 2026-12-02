using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Samples;

/// <summary>
/// How fast does the service answer, and how much traffic does it take? Start samples/SampleApi first.
/// A class-level [LoadTest] runs only the load jobs: a micro-benchmark of a network call says little.
/// </summary>
/// <remarks>
/// The first two profiles are the closed model: 16 and then 64 callers, each calling back to back. The third is the
/// open model: 2,000 requests a second, reached over a 5-second ramp-up, with up to 200 in flight; it fails the case
/// when p99 goes above 50 ms.
/// </remarks>
[LoadTest(Workers = 16, DurationSeconds = 10)]
[LoadTest(Workers = 64, DurationSeconds = 10)]
[LoadTest(TargetRps = 2_000, Workers = 200, RampUpSeconds = 5, DurationSeconds = 20, MaxP99Milliseconds = 50)]
public class OrdersApi
{
    private static readonly HttpClient Client = new() { BaseAddress = new Uri("http://localhost:5080") };

    [Benchmark]
    public async Task Ping()
    {
        using var response = await Client.GetAsync(new Uri("/ping", UriKind.Relative));
        response.EnsureSuccessStatusCode();
    }

    [Benchmark]
    public async Task Work5ms()
    {
        using var response = await Client.GetAsync(new Uri("/work?ms=5", UriKind.Relative));
        response.EnsureSuccessStatusCode();
    }
}
