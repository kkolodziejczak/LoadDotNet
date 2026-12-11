# Settings reference

Every load profile is configured through `[LoadTest]` properties, or the same properties of `[LoadMix]` for a [mix](mixes.md), where each call is one visit. Settings are validated before any benchmark runs, and there is no CLI override for `[LoadTest]` properties at run time.

## Load shape

| Setting | Default | Allowed | What it does |
|---|---|---|---|
| `Workers` | `0` (one per logical processor) | `0` to `100,000` | Concurrent callers in the closed model; maximum calls in flight in the open model. |
| `TargetRps` | `0` (closed model) | `0` to `10,000,000` | Open model arrival rate in calls per second. `0` keeps the closed model. |
| `MaxQueue` | `0` (default queue) | `0` to `10,000,000`; only with `TargetRps > 0` or a rate shape | Open model limit on how many due calls may wait for a free worker before new arrivals are dropped. The queue gets a few more slots on top for calls released 100 µs early (1 at 10,000 calls per second), and a call that is already due can use them too. |
| `Shape` | none | the name of a public property, field or method of the class that returns a `LoadShape` | Load over time in stages: ramp, hold, spike, ramp down. Replaces `DurationSeconds`, `RampUpSeconds` and `TargetRps`. See [load models](load-models.md#load-over-time-shapes). |

When `MaxQueue` is `0`, the queue allows the larger of `Workers` and 10 ms worth of arrivals at the peak rate (plus room for arrivals released 100 µs early). Setting `MaxQueue` without `TargetRps > 0` or a rate shape fails validation up front.

Each worker keeps three counters per second of the window, 24 bytes, so `Workers` times the longer of `DurationSeconds` and `WarmupSeconds` may use at most 1 GiB: 1,000 workers can run for about 12 hours, 100,000 workers for about 7 minutes. With a worker shape, its peak counts as `Workers` and its stages as `DurationSeconds`.

## Timing

| Setting | Default | Allowed | What it does |
|---|---|---|---|
| `DurationSeconds` | `10` | `0.001` to `86,400` | Length of the measured window, in seconds. |
| `WarmupSeconds` | `2` | `0`, or `0.001` to `86,400` | Discarded warmup under the same load before measurement. `0` skips warmup. |
| `DrainTimeoutSeconds` | `10` | `0` to `86,400` | How long to wait for in-flight calls to finish after the window ends. |
| `RampUpSeconds` | `0` | `0` to less than `DurationSeconds` | Time at the start of the measured window over which load builds up. |

Warmup runs at full load without ramp-up; with a `Shape`, it holds the shape's first level above zero. During `RampUpSeconds`, latency and errors are recorded as part of the measured window, while `Ops/s` and `MinOpsPerSecond` are calculated over the steady portion after the ramp-up ends. See [load models](load-models.md) for how ramp-up behaves in closed vs open runs.

## Limits

| Setting | Default | Allowed | What it does |
|---|---|---|---|
| `MaxP50Milliseconds` | `0` (no limit) | `0.0001` (100 ns) to `86,400,000` | Fails the case when median latency exceeds this value. |
| `MaxP90Milliseconds` | `0` (no limit) | `0.0001` (100 ns) to `86,400,000` | Fails the case when p90 latency exceeds this value. |
| `MaxP99Milliseconds` | `0` (no limit) | `0.0001` (100 ns) to `86,400,000` | Fails the case when p99 latency exceeds this value. |
| `MaxLatencyMilliseconds` | `0` (no limit) | `0.0001` (100 ns) to `86,400,000` | Fails the case when the slowest successful call exceeds this value. |
| `MinOpsPerSecond` | `0` (no limit) | `0` or more | Fails the case when `Ops/s` after ramp-up (with a `Shape`: over its held stages) falls below this value. |
| `MaxErrorRatio` | `0` (no failed calls) | `0` to `1` | Share of calls allowed to throw (`0.01` = 1%, `1` = never fail for errors). |
| `MaxDroppedRatio` | `0` (no dropped arrivals) | `0` to `1` | Open model share of arrivals allowed to be dropped (`0` fails on the first drop). |
| `AllowAbandonedWorkers` | `false` | `true` or `false` | If `true`, workers still inside a call past `DrainTimeoutSeconds` do not fail the case. |

Latency limits are compared with the value the summary shows, which can read up to 0.8 % above the exact percentile (the histogram's bucket width). `MaxErrorRatio`, `MaxDroppedRatio`, and `AllowAbandonedWorkers` are strict by default. Setting `AllowAbandonedWorkers = true` reports the calls that finished, but leaves out the stuck workers' calls (which makes latency look better than reality) and still skips `[GlobalCleanup]` so cleanup does not race the stuck call. Regardless of limits, a case with zero successful calls always fails because there is no latency to report.

```csharp
[Benchmark]
[LoadTest(Workers = 64, DurationSeconds = 30, MaxP99Milliseconds = 50, MaxErrorRatio = 0.01)]
public async Task GetOrder() => await client.GetOrderAsync(42);
```

See [limits and CI](limits-and-ci.md) for failure messages and exit code handling.

## Naming

| Setting | Default | Allowed | What it does |
|---|---|---|---|
| `Name` | generated | any string | Job name shown in the BenchmarkDotNet summary table. |

When you omit `Name`, LoadDotNet builds one from the model, `Workers`, and every timing setting that differs from its default:

- Closed model base: `Load-{workers}w` (for example, `Load-16w`)
- Open model base: `Load-{rate}rps-{workers}w` (for example, `Load-2000rps-200w`)
- A mix starts with `Mix-` instead of `Load-` (for example, `Mix-20rps-64w`)
- With a `Shape`, its name instead of the model, workers and duration: `Load-Spike`, or `Load-Spike-600w` when `Workers` is set too
- Non-default timing suffixes: `-{DurationSeconds}s`, `-{WarmupSeconds}s-warmup`, `-{DrainTimeoutSeconds}s-drain`, `-{RampUpSeconds}s-ramp`

Examples of generated names: `Load-2w-1s-0.2s-warmup`, `Load-4w-1s-0s-warmup-0.5s-ramp`, `Load-1000rps-4w-1s-0s-warmup`.

Limits and `MaxQueue` are not part of the generated name. If you attach two `[LoadTest]` attributes to the same method that differ only in limits or `MaxQueue`, they collide on the same job name and stop the run during validation. Give each one its own `Name`:

```csharp
[Benchmark]
[LoadTest(TargetRps = 2_000, Workers = 100, MaxQueue = 50, Name = "SmallQueue")]
[LoadTest(TargetRps = 2_000, Workers = 100, MaxQueue = 2_000, Name = "LargeQueue")]
public Task Handle() => _service.HandleAsync();
```

## Class vs method placement

You can put `[LoadTest]` on a method, a class, or an assembly, and you can repeat it to run several load profiles in one run.

On a **method**, `[LoadTest]` adds a load job for that method while keeping BenchmarkDotNet's default micro-benchmark job. Both rows appear in the summary.

On a **class** or **assembly**, `[LoadTest]` applies to every `[Benchmark]` method in scope. Because BenchmarkDotNet adds its default job only to classes that have no job attributes, a class-level `[LoadTest]` replaces the micro-benchmark. That is usually what you want for HTTP or database benchmarks where a single-threaded micro-benchmark says little. If you want the micro-benchmark alongside a class-level `[LoadTest]`, add a job attribute such as `[SimpleJob]` to the class too:

```csharp
[SimpleJob(baseline: true)]
[LoadTest(Workers = 8, DurationSeconds = 5)]
public class CacheBenchmarks
{
    [Benchmark]
    public string? Get() => _cache.TryGetValue(42, out var value) ? value : null;
}
```
