# LoadDotNet

LoadDotNet plugs a load-testing engine into [BenchmarkDotNet](https://github.com/dotnet/BenchmarkDotNet). Put `[LoadTest]` on a `[Benchmark]` method, class, or assembly, and BenchmarkDotNet runs it under concurrent load alongside your normal benchmarks. Throughput, latency percentiles, errors, and dropped arrivals show up in the same summary table and in BenchmarkDotNet's exporters (CSV, HTML, Markdown, and the full JSON export; the brief JSON export leaves metrics out).

```csharp
using BenchmarkDotNet.Attributes;
using LoadDotNet;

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
}
```

If you already write benchmarks in C#, you do not need a separate load tool or a second copy of your client code. LoadDotNet runs inside BenchmarkDotNet's process isolation and inherits `[Params]`, `[Arguments]`, `[GlobalSetup]`, `[GlobalCleanup]`, job settings such as runtime and Server GC, memory and threading diagnosers, and all exporters. Use the closed model to see how much traffic your code or service handles, or the open model to hold a target arrival rate and fail a CI build when latency or error limits break.

## Pacing accuracy

In the open model, a dedicated pacer thread schedules arrivals and each call's latency counts from when it was due, not when a worker picked it up. On an Intel Core i7-11850H running Windows 11 (10.0.26300), .NET 10.0.14, and BenchmarkDotNet 0.15.8 (measured 2026-12-02), a method that busy-waits 100 µs per call with 4 workers, a 5 s measured window, and a 1 s warmup produced:

| Profile | Ops/s | p50 | p90 | p99 | Max | Dropped |
|---|---:|---:|---:|---:|---:|---:|
| TargetRps = 2,000 | 2,000 | 100.9 µs | 100.9 µs | 107.0 µs | 2,868 µs | 0 |
| TargetRps = 10,000, RampUpSeconds = 2 | 10,000 | 100.4 µs | 100.9 µs | 101.4 µs | 549 µs | 0 |

Measured median latency stays within about 1 µs of the 100 µs call, so the pacer adds very little of its own overhead.

## Quick start

LoadDotNet currently targets .NET 10 (`net10.0`) and is published as a prerelease (`0.15.8-alpha.1`). Add the package to your benchmark project:

```bash
dotnet add package LoadDotNet --prerelease
```

Put `[LoadTest]` on a `[Benchmark]` method or class, then return `LoadTests.ExitCode` from `Main` so failed cases return exit code `1`:

```csharp
using BenchmarkDotNet.Running;
using LoadDotNet;

return LoadTests.ExitCode(BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args));
```

If you use `BenchmarkRunner.Run<MyBenchmarks>()` instead of `BenchmarkSwitcher`, `LoadTests.ExitCode` also accepts a single `Summary`.

Run the project in Release mode:

```bash
dotnet run -c Release
```

## Documentation

- [Load models](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/load-models.md) explains the closed and open models, what `Workers` means in each, ramp-up, queueing, and why latency starts at the due time.
- [Settings reference](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/settings.md) lists every `[LoadTest]` property with defaults, allowed values, default job names, and class vs method placement.
- [Mixes](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/mixes.md) runs several kinds of users at once with `[LoadMix]` and `[User]`, each by its share, and times each request of a visit on its own with `Load.Step`.
- [Workers](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/workers.md) shows how each worker keeps its own login or client with `WorkerLocal<T>` and `[WorkerSetup]`, and how a call reports an error answer with `Load.Fail`.
- [Limits and CI](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/limits-and-ci.md) covers strict defaults, how to relax them, failure output, pre-run validation, and `LoadTests.ExitCode` in CI.
- [Reading results](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/reading-results.md) walks through a real summary table, `Mean` and `Ratio` under load, `NA` vs `-`, `EngineFactory`, and the console log line.
- [Examples](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/examples.md) has copyable recipes for closed headroom sweeps, rate-limited HTTP checks, CI smoke tests, error budgets, baselines, and sync vs async methods.

Runnable samples are in [OrdersApi.cs](https://github.com/kkolodziejczak/LoadDotNet/blob/master/samples/LoadDotNet.Samples/OrdersApi.cs), [SignedInUsers.cs](https://github.com/kkolodziejczak/LoadDotNet/blob/master/samples/LoadDotNet.Samples/SignedInUsers.cs) (each worker signs in once and reports error answers with `Load.Fail`), [ShopVisitors.cs](https://github.com/kkolodziejczak/LoadDotNet/blob/master/samples/LoadDotNet.Samples/ShopVisitors.cs) (a mix of browsers and buyers, with steps and pauses), and [Lookup.cs](https://github.com/kkolodziejczak/LoadDotNet/blob/master/samples/LoadDotNet.Samples/Lookup.cs).

## Versioning

The package version matches the BenchmarkDotNet version it is built for and depends on: LoadDotNet `0.15.8` runs on BenchmarkDotNet `0.15.8`. LoadDotNet's own fixes add a fourth number (`0.15.8.1`), and prereleases add a label (`0.15.8-alpha.1`).

## License

MIT
