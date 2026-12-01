using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Samples;

/// <summary>
/// How fast does the service answer, and how many requests per second does it take? Start samples/SampleApi first.
/// A class-level [LoadTest] runs only the load jobs: a micro-benchmark of a network call says little.
/// </summary>
[LoadTest(Workers = 16, DurationSeconds = 10)]
[LoadTest(Workers = 64, DurationSeconds = 10)]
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
