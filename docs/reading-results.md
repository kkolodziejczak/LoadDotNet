# Reading results

LoadDotNet reports its metrics as BenchmarkDotNet columns, so they appear in the console summary table and in BenchmarkDotNet's exporters: CSV, HTML, Markdown, and the full JSON export. The brief JSON export leaves all metrics out, BenchmarkDotNet's own included.

Here is real output from running `samples/LoadDotNet.Samples --filter *OrdersApi*` against `SampleApi` on localhost (Intel Core i7-11850H, Windows 11 (10.0.26300), .NET 10.0.14, BenchmarkDotNet 0.15.8, measured 2026-12-02, exit code 0):

| Method  | Job                           | EngineFactory                                                                           | Mean        | Error | Ops/s  | p50         | p90         | p99         | Max          | Errors | Dropped |
|---------|-------------------------------|-----------------------------------------------------------------------------------------|------------:|------:|-------:|------------:|------------:|------------:|-------------:|-------:|--------:|
| Ping    | Load-16w                      | Workers=16                                                                              |    241.8 us |    NA | 66,067 |    196.6 us |    340.0 us |    991.2 us |  56,247.7 us |      - |      NA |
| Work5ms | Load-16w                      | Workers=16                                                                              | 15,524.2 us |    NA |  1,032 | 15,532.0 us | 16,121.9 us | 16,449.5 us |  18,153.3 us |      - |      NA |
| Ping    | Load-2000rps-200w-20s-5s-ramp | Workers=200, TargetRps=2000, DurationSeconds=20, RampUpSeconds=5, MaxP99Milliseconds=50 |    141.4 us |    NA |  2,000 |    125.4 us |    182.3 us |    241.7 us |  18,446.9 us |      - |       - |
| Work5ms | Load-2000rps-200w-20s-5s-ramp | Workers=200, TargetRps=2000, DurationSeconds=20, RampUpSeconds=5, MaxP99Milliseconds=50 |  8,194.0 us |    NA |  2,000 |  6,586.4 us | 11,862.0 us | 19,136.5 us | 206,422.0 us |      - |       - |
| Ping    | Load-64w                      | Workers=64                                                                              |    825.6 us |    NA | 77,478 |    606.2 us |  1,040.4 us |  4,915.2 us |  73,389.0 us |      - |      NA |
| Work5ms | Load-64w                      | Workers=64                                                                              | 15,542.0 us |    NA |  4,122 | 15,597.6 us | 16,121.9 us | 16,646.1 us |  31,143.4 us |      - |      NA |

## Load columns

LoadDotNet adds seven columns in this order, and an eighth, `Top error`, when calls failed:

| Column | Meaning |
|---|---|
| `Ops/s` | Operations per second across all workers after the ramp-up, or over the stages of a [shape](load-models.md#load-over-time-shapes) that hold a level, failed calls included. |
| `p50` | Median latency of one successful call under load. |
| `p90` | 90th percentile latency of one successful call under load. |
| `p99` | 99th percentile latency of one successful call under load. |
| `Max` | Slowest successful call under load. |
| `Errors` | Number of calls that failed: they threw, or called `Load.Fail("reason")`. Failed calls are counted here and excluded from latency percentiles. |
| `Dropped` | Open model only: arrivals offered but never called, because every worker was busy and the queue was full, the pacer could not keep up, or the drain timeout ended the phase first. |
| `Top error` | Shown only when a case in the summary had failed calls: the most common reason and how many calls failed for it, such as `2,500 × TimeoutException: too slow`. A reason is the exception's type and message, or the text given to `Load.Fail`, on one line, with half a surrogate pair shown as `�`. The log keeps up to 200 characters of it; the column shows up to 60, and a `\|` in it as `¦`. Each worker holds up to 64 different reasons; once one sees more, the counts are lower bounds, shown as `≥ 2,500 × …`, and the order may differ from the truth. |

## `Mean` and `Ratio` under load

On a load job row, BenchmarkDotNet's `Mean` column becomes the mean latency of one successful operation under load. If you also run a micro-benchmark job on the same method and mark it as the baseline with `[SimpleJob(baseline: true)]`, BenchmarkDotNet's `Ratio` column shows how much slower a single call gets under concurrency compared to running alone.

## `NA` and `-`

BenchmarkDotNet prints `NA` when a column does not apply to a row, and `-` when the measured value is zero.

- `Dropped` shows `NA` on closed-model rows (the closed model never drops arrivals) and `-` on open-model rows when zero arrivals were dropped.
- Micro-benchmark rows show `NA` in every load column, and BenchmarkDotNet's `Error` column shows `NA` on load rows.
- `Errors` shows `-` when zero calls failed, and so does `Top error`. `Top error` shows `NA` on a load row that has no
  result to show, such as a case whose `[WorkerSetup]` failed, and `report lost` on one whose report LoadDotNet could
  not read back, such as one cut short by a crash, or that passed without one: its load columns stay empty.
- A case whose process cannot write its report fails, and the log names the file:
  `LoadDotNet: the report could not be written to …`.
- Very fast methods can also show `p50` as `-`. On Windows, a clock tick is 100 ns, so calls shorter than 100 ns measure as zero.

## A mix and its steps

A [mix](mixes.md) shows as one row, `Mix`, timed per visit with its pauses. Its steps, and the steps of any load test
that takes them with `Load.Step`, are in a steps table after the summary and in `{class}-report-steps.csv`; see
[reading a mix](mixes.md#reading-a-mix).

## Each second: the timeline

The summary gives one number per metric for the whole window. To see how the load moved within it, for example
through a [shape's](load-models.md#load-over-time-shapes) ramps and spike, read `{class}-report-timeline.csv` next to
BenchmarkDotNet's reports. It has a row per load case and second of the measured window (the warmup is left out):

```csv
Case,Job,Parameters,Second,Calls,Errors,Mean (ns)
OrdersApi.Ping,Load-16w,,0,65812,0,242108
OrdersApi.Ping,Load-16w,,1,66340,0,240991
```

- `Second` counts from the start of the window. When the window is not a whole number of seconds, its last row is
  only part of a second.
- `Calls` counts calls that started in that second (in the open model, that were due in it, as latency counts from the due time), failed ones included; `Errors` counts the failed ones.
- `Mean (ns)` is the mean latency of that second's successful calls, empty when none succeeded. LoadDotNet keeps
  percentiles for the whole window only, so the timeline has no per-second percentiles.

## `EngineFactory`

BenchmarkDotNet displays the `EngineFactory` column whenever jobs use different engine settings. LoadDotNet prints each load job's settings there using the same property names as `[LoadTest]`, for example `Workers=4, TargetRps=10000, DurationSeconds=5, WarmupSeconds=1, RampUpSeconds=2` (or `Workers=16` when every other setting is at its default), after `Mix: ` for a [mix](mixes.md). That makes exported CSV, JSON, and Markdown tables self-describing even when you give jobs short custom names like `Smoke`.

## The console log lines

For each load case, LoadDotNet writes a summary line to the benchmark console log before checking limits, and after
it the steps table when calls took steps:

```text
// LoadDotNet: Ops/s 10,000, p50 100.351 µs, p90 100.863 µs, p99 101.375 µs, Max 549 µs, Errors 0, Dropped 0
```

When calls failed, a second line lists why, the most common reason first. It shows up to five reasons and sums up the rest:

```text
// LoadDotNet: errors: 2,500 × TimeoutException: too slow; 12 × HttpRequestException: Connection refused
```

Each worker keeps up to 64 different reasons, so messages that change with every call, such as ones that contain an id, cannot fill the memory. Errors past those are still counted in `Errors`, and the log line sums them up as `other reasons`. Once a worker saw more than 64, a reason that fails more than one call in 64 is still held, but every count is a lower bound and the sum an upper one, and the order may differ from the truth:

```text
// LoadDotNet: errors: ≥ 2,480 × TimeoutException: too slow; up to 140 × other reasons
```

When a case fails a limit, or a worker stays stuck in a call, BenchmarkDotNet drops its numbers from the final summary table, but these log lines stay in the output above it so you can still inspect what the run measured.
