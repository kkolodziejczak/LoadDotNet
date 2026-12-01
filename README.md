# LoadDotNet

Load testing for [BenchmarkDotNet](https://github.com/dotnet/BenchmarkDotNet). Add `[LoadTest]` to a `[Benchmark]`
method and BenchmarkDotNet also runs it under concurrent load: throughput, latency percentiles and errors appear in
the same summary table and in every exporter.

> Early preview: closed-model load only (a fixed number of concurrent callers). Install the prerelease with
> `dotnet add package LoadDotNet --prerelease`.

```csharp
public class OrdersApi
{
    private static readonly HttpClient Client = new() { BaseAddress = new Uri("http://localhost:5080") };

    [Benchmark]
    [LoadTest(Workers = 64, DurationSeconds = 10)]
    public async Task Ping()
    {
        using var response = await Client.GetAsync(new Uri("/ping", UriKind.Relative));
        response.EnsureSuccessStatusCode();
    }
}
```

| Method | Job      | Mean     | Ops/s  | p50      | p90      | p99        | Max         | Errors |
|------- |--------- |---------:|-------:|---------:|---------:|-----------:|------------:|-------:|
| Ping   | Load-64w | 657.8 us | 98,264 | 475.1 us | 905.2 us | 3,866.6 us | 67,825.2 us |      - |

- **Workers**: concurrent callers, each calling the method back to back. Synchronous methods get their own threads;
  `Task` and `ValueTask` methods are awaited on the thread pool.
- **Mean** is the mean latency of one call under load. Mark the micro-benchmark job as the baseline
  (`[SimpleJob(baseline: true)]`) and the Ratio column shows how much slower a call gets under load.
- **Errors** are calls that threw. They are counted, not timed.
- The package version matches the BenchmarkDotNet version it is built for: LoadDotNet 0.15.8 runs on
  BenchmarkDotNet 0.15.8.

## License

MIT
