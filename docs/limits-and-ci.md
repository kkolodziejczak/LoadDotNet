# Limits and CI

LoadDotNet can turn a benchmark run into a pass/fail gate for CI. You set latency ceilings and a throughput floor on `[LoadTest]`, and three failure conditions are already active by default.

## Strict defaults and how to relax them

Latency limits (`MaxP50Milliseconds`, `MaxP90Milliseconds`, `MaxP99Milliseconds`, `MaxLatencyMilliseconds`) and the throughput floor (`MinOpsPerSecond`) default to `0` (disabled). Three other checks are on by default.

Any failed call fails the case (`MaxErrorRatio = 0`): one that throws, or one that reports an error answer with `Load.Fail("reason")` (see [Workers](workers.md#failing-a-call-without-throwing)). If your target has an error budget, set `MaxErrorRatio` between `0` and `1`: `0.01` allows up to 1% failed calls, and `1` disables error failures.

In the open model, any dropped arrival fails the case (`MaxDroppedRatio = 0`) because it means the target rate was not actually offered. Raising `Workers` or `MaxQueue` is usually better than relaxing this, since it removes the bottleneck in the load generator. If you still want to tolerate drops, raise `MaxDroppedRatio` up to `1`.

If a worker is still inside a call when `DrainTimeoutSeconds` expires, the case fails (`AllowAbandonedWorkers = false`) and `[GlobalCleanup]` is skipped so cleanup does not race the stuck call. The same happens when a phase ends with an exception while a call may still run; once LoadDotNet knows every worker has left its calls, cleanup runs as usual. Setting `AllowAbandonedWorkers = true` reports the calls that finished instead, leaving the stuck workers' calls out (which makes latency look better than what actually happened). `[GlobalCleanup]` is still skipped.

One rule cannot be relaxed: if a case finishes with zero successful calls, it always fails (`all N calls failed. Most often: …` or `no call completed in the measured window.`) because there is no latency to report.

## What a failure looks like

When a limit breaks, BenchmarkDotNet marks the case as failed and the summary table has no numbers for it. The measured numbers are still in the case's `// LoadDotNet:` log line, and the log then lists each broken limit showing the measured value, the configured limit, and the setting name (numbers below are illustrative):

```text
LoadDotNet: p99 latency 1.002 ms is above the limit of 500 µs. (MaxP99Milliseconds = 0.5)
LoadDotNet: 3 of 6,104 calls failed (0.05%), above the limit of 0%. Most often: 3 × HttpRequestException: Connection refused (MaxErrorRatio = 0)
LoadDotNet: 412 of 500 arrivals were dropped (82.4%) because every worker was busy and the queue was full, the pacer could not keep up, or the phase was over first, above the limit of 0%. (MaxDroppedRatio = 0)
```

## Checks done before the run

LoadDotNet validates your setup through BenchmarkDotNet's validator before any benchmark executes.

Out-of-range `[LoadTest]` values fail that individual case while the rest of the run continues, and its `[GlobalSetup]` does not run:

```text
... has a [LoadTest] setting out of range: DurationSeconds must be from 0.001 to 86,400 (one day).
```

Putting two `[LoadTest]` profiles with the same `Name` and different settings on the same method is a critical validation error and stops the whole run before it starts:

```text
... has [LoadTest] profiles named Load-Smoke with different settings (...); give each one its own Name.
```

A few BenchmarkDotNet features do not work with concurrent load and are also rejected before the run:

- In-process toolchains (`--inProcess`)
- More than one process (`--launchCount`, `[ProcessCount]`, or launch-variance analysis)
- `[IterationSetup]` and `[IterationCleanup]` (use `[GlobalSetup]` and `[GlobalCleanup]` instead)

## Returning an exit code for CI

BenchmarkDotNet does not report failed cases through the process exit code, so a failed case would still let CI pass. Wrap your run in `LoadTests.ExitCode` and return it from `Main`:

```csharp
using BenchmarkDotNet.Running;
using LoadDotNet;

return LoadTests.ExitCode(BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args));
```

If you run a single benchmark class with `BenchmarkRunner.Run<MyBenchmarks>()`, there is an overload of `LoadTests.ExitCode` that takes a single `Summary`.

`LoadTests.ExitCode` returns `1` when any case failed or a critical validation error stopped the run, and `0` otherwise. That lets a standard CI step fail the workflow when a limit breaks:

```yaml
- name: Run load smoke tests
  run: dotnet run -c Release --project benchmarks/MyService.Benchmarks -- --filter *Smoke*
```

See [settings reference](settings.md) for every limit property and [examples](examples.md) for a complete CI smoke test benchmark.
