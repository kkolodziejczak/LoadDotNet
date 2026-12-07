# LoadDotNet

LoadDotNet is a load-testing engine that plugs into BenchmarkDotNet. Put `[LoadTest]` on a `[Benchmark]` method (or class, or assembly) to run it under concurrent load inside your existing benchmark project.

## Install

```bash
dotnet add package LoadDotNet --prerelease
```

LoadDotNet targets .NET 10 (`net10.0`). The package version matches the BenchmarkDotNet version it runs on: `0.15.8` runs on BenchmarkDotNet `0.15.8`.

## Getting started

```csharp
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using LoadDotNet;

return LoadTests.ExitCode(BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args));

public class OrdersBenchmarks
{
    private static readonly HttpClient Client = new() { BaseAddress = new Uri("http://localhost:5080") };

    [Benchmark]
    [LoadTest(Workers = 16, MaxP99Milliseconds = 50)]
    public async Task Ping()
    {
        using var response = await Client.GetAsync(new Uri("/ping", UriKind.Relative));
        response.EnsureSuccessStatusCode();
    }
}
```

Every setting has a default, so you only set what you want to change. To hold a fixed arrival rate (open model) instead of running callers back to back, set `TargetRps`: `[LoadTest(TargetRps = 2_000, Workers = 200)]`.

## What you get

Each load job adds `Ops/s`, `p50`, `p90`, `p99`, `Max`, `Errors`, (for the open model) `Dropped`, and (when calls failed) `Top error` to BenchmarkDotNet's summary table and exporters. A broken limit fails the case, including any failed call or dropped arrival by default, and `LoadTests.ExitCode` returns `1`.

## Documentation

- [Documentation index](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/README.md)
- [Load models](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/load-models.md)
- [Settings reference](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/settings.md)
- [Workers](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/workers.md)
- [Limits and CI](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/limits-and-ci.md)
- [Reading results](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/reading-results.md)
- [Examples](https://github.com/kkolodziejczak/LoadDotNet/blob/master/docs/examples.md)
- [GitHub repository](https://github.com/kkolodziejczak/LoadDotNet)

## License

MIT
