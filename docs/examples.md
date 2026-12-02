# Examples

Every snippet below compiles against `[LoadTest]` and can be copied into a BenchmarkDotNet project. See [settings reference](settings.md) for defaults and allowed ranges.

## Find headroom with several closed profiles

Stack multiple `[LoadTest]` attributes on a class to step up concurrency and see where throughput levels off or tail latency climbs. Putting `[LoadTest]` on the class omits the default single-threaded micro-benchmark.

```csharp
using BenchmarkDotNet.Attributes;
using LoadDotNet;

[LoadTest(Workers = 16, DurationSeconds = 10)]
[LoadTest(Workers = 64, DurationSeconds = 10)]
[LoadTest(Workers = 128, DurationSeconds = 10)]
public class OrdersHeadroom
{
    private static readonly HttpClient Client = new() { BaseAddress = new Uri("http://localhost:5080") };

    [Benchmark]
    public async Task Ping()
    {
        using var response = await Client.GetAsync(new Uri("/ping", UriKind.Relative));
        response.EnsureSuccessStatusCode();
    }
}
```

## HTTP endpoint at a target rate with a ramp-up and a p99 limit

Set `TargetRps` to switch to the open model, give `Workers` enough headroom for in-flight requests, ramp up smoothly over the start of the window, and fail if p99 goes above 50 ms.

```csharp
using BenchmarkDotNet.Attributes;
using LoadDotNet;

[LoadTest(TargetRps = 2_000, Workers = 200, RampUpSeconds = 5, DurationSeconds = 20, MaxP99Milliseconds = 50)]
public class OrdersRateTest
{
    private static readonly HttpClient Client = new() { BaseAddress = new Uri("http://localhost:5080") };

    [Benchmark]
    public async Task Work5ms()
    {
        using var response = await Client.GetAsync(new Uri("/work?ms=5", UriKind.Relative));
        response.EnsureSuccessStatusCode();
    }
}
```

## A CI smoke test

Keep warmup and duration short for pull requests, give the job a clear `Name`, set latency and throughput limits, and return `LoadTests.ExitCode` from `Program.cs` so CI fails when a limit breaks.

```csharp
using BenchmarkDotNet.Attributes;
using LoadDotNet;

[LoadTest(
    Name = "Smoke",
    TargetRps = 500,
    Workers = 64,
    WarmupSeconds = 1,
    DurationSeconds = 5,
    MaxP99Milliseconds = 25,
    MinOpsPerSecond = 490)]
public class ApiSmokeTests
{
    private static readonly HttpClient Client = new() { BaseAddress = new Uri("http://localhost:5080") };

    [Benchmark]
    public async Task Health()
    {
        using var response = await Client.GetAsync(new Uri("/ping", UriKind.Relative));
        response.EnsureSuccessStatusCode();
    }
}
```

```csharp
using BenchmarkDotNet.Running;
using LoadDotNet;

return LoadTests.ExitCode(BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args));
```

## Allowing some errors

By default, a single exception fails the case (`MaxErrorRatio = 0`). Raise `MaxErrorRatio` when an endpoint or downstream dependency has a non-zero error budget (`0.01` allows up to 1% failed calls).

```csharp
using BenchmarkDotNet.Attributes;
using LoadDotNet;

public class FlakyDownstream
{
    private static readonly HttpClient Client = new() { BaseAddress = new Uri("http://localhost:5080") };

    [Benchmark]
    [LoadTest(Workers = 32, DurationSeconds = 15, MaxErrorRatio = 0.01, MaxP99Milliseconds = 100)]
    public async Task CallUpstream()
    {
        using var response = await Client.GetAsync(new Uri("/work?ms=5", UriKind.Relative));
        response.EnsureSuccessStatusCode();
    }
}
```

## Comparing micro vs load with a baseline

Add `[SimpleJob(baseline: true)]` alongside `[LoadTest]` so BenchmarkDotNet keeps the single-threaded micro-benchmark and computes `Ratio` against it. Here `Ratio` shows how much slower one lookup gets when 8 threads contend on the dictionary.

```csharp
using System.Collections.Concurrent;
using System.Globalization;
using BenchmarkDotNet.Attributes;
using LoadDotNet;

[SimpleJob(baseline: true)]
[LoadTest(Workers = 8, DurationSeconds = 5)]
public class Lookup
{
    private readonly ConcurrentDictionary<int, string> _cache = new();

    [Params(1_000)]
    public int Keys { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        for (var key = 0; key < Keys; key++) _cache[key] = key.ToString(CultureInfo.InvariantCulture);
    }

    [Benchmark]
    public string? Get() => _cache.TryGetValue(Keys / 2, out var value) ? value : null;
}
```

## Sync and async methods

Synchronous methods run on dedicated threads (one per worker), while `Task`, `Task<T>`, `ValueTask`, and `ValueTask<T>` methods are awaited on the thread pool. `IAsyncEnumerable<T>` is not supported and is rejected at run time.

```csharp
using BenchmarkDotNet.Attributes;
using LoadDotNet;

[LoadTest(Workers = 8, DurationSeconds = 5)]
public class SyncAndAsync
{
    private static readonly HttpClient Client = new() { BaseAddress = new Uri("http://localhost:5080") };

    [Benchmark]
    public int ComputeSync() => HashCode.Combine(42, Environment.CurrentManagedThreadId);

    [Benchmark]
    public async Task<int> FetchTask()
    {
        using var response = await Client.GetAsync(new Uri("/ping", UriKind.Relative));
        response.EnsureSuccessStatusCode();
        return (int)response.StatusCode;
    }

    [Benchmark]
    public async ValueTask<int> FetchValueTask()
    {
        await Task.Yield();
        return 1;
    }
}
```
