# Plan

What LoadDotNet can do, what comes next, and what is not decided yet. Smaller deferred work is in [TODO.md](TODO.md);
how to release is in [AGENTS.md](AGENTS.md). Keep this file current: a finished item moves to "Done" in the same commit.

| Group | Gives you | State |
|---|---|---|
| G1 | Measure one method or endpoint under load | slices 1 to 3 done, 4 and 5 left |
| G2 | Realistic traffic: a mix of user types, steps inside a visit | spike done, shape agreed |
| G3 | Observe and CI: HTTP metrics, OpenTelemetry, JUnit | not started |
| G4 | Browser users (Playwright) | not started |
| G5 | BenchmarkDotNet 0.16 | not started |

## Done

- G1 slice 1: the engine inside BenchmarkDotNet, closed model, latency percentiles, CI. On nuget.org as
  `0.15.8-alpha.1`.
- G1 slice 2: open model (`TargetRps`), ramp-up, limits that fail a case, validation before the run,
  `LoadTests.ExitCode`, docs. On `master`, not on nuget.org yet.
- G1 slice 3: state per worker (`WorkerLocal<T>`, `[WorkerSetup]`), `Load.Fail`, reasons for errors in the log and a
  `Top error` column, the `SignedInUsers` HTTP sample, docs in `docs/workers.md`. On `master`, not on nuget.org yet.

## Next: the rest of G1

### Slice 3 follow-ups (from the review of PR #1)

- [ ] A failed call that returns between being recorded and leaving its call counts as abandoned (older than slice 3).
- [x] A `WindowOpening` observer that throws leaves the workers waiting at the start gate (older than slice 3).
- [x] A lost or unreadable report file is dropped without a message, and a report file that cannot be written loses the
      result (older than slice 3).
- [x] `[GlobalCleanup]` and the disposal of kept values are skipped after any phase that threw, even when no worker
      can still be in a call.
- [ ] Core API edges: a `LoadPhase` made without worker states never disposes their values; a setup run again after a
      failure replaces the failed attempt's values without disposing them; `DisposeValues` leaves workers marked set up.
- [ ] A `new` method that hides a `[WorkerSetup]` method is ignored, and the base method runs.
- [ ] Reasons: exception types with the same name in other namespaces count as one; two long reasons with the same
      200-character start count as one; a reason called "other reasons" reads like the sum; the surrogate-safe cut
      is written twice (Core and the column).
- [ ] Disposing kept values has no time limit, like `[WorkerSetup]`.

From the second review (P3s left open):

- [ ] Disposal: `DisposeAsync` is waited for synchronously, so a single-thread `SynchronizationContext` that
      `[GlobalSetup]` installs deadlocks it; a kept `Task` that has not finished throws from `Dispose`, which fails the
      case; the "no WorkerLocal value is disposed" line shows even when no value was kept.
- [ ] Reasons and verdicts: the report reader accepts negative, duplicate or impossible counts; "Most often" in the
      all-failed verdict can name an approximate leader once counts are lower bounds; "no call completed" does not say
      that every arrival was dropped; `Top error` can show an earlier launch's report when a later one wrote none.
- [ ] Costs: the first failed call of a process builds the 65,536-character separator table; once a worker's tally is
      full, each new reason scans its 64 entries.
- [ ] Tests: no adapter test for the warmup-abandonment skip, for disposal after a failed `[WorkerSetup]`, for a value
      that is both `IDisposable` and `IAsyncDisposable`, or for the `≥` and "up to" wording in the summary; two
      `WorkerStatesTests` use 50 ms of real time outside the serial collection; `SlowToSetUp` cannot see one slow setup
      through p99.

### Slice 4: load over time

- [ ] A load shape in `LoadProfile`: a list of stages, each a rate or a worker count over time. Today it holds one
      optional `ArrivalRate` and one leading `RampUp`, and `ArrivalModel.For` picks the model from them. Do this first,
      so a new model is one new class.
- [ ] Stages: ramp, hold, spike, ramp down.
- [ ] Per-second timeline as LoadDotNet's own CSV file; BenchmarkDotNet's own output stays unchanged.
- [ ] Equal-size batches of calls for BenchmarkDotNet instead of one measurement, so Error and StdDev show; Mean and
      Ratio stay exact. Decide together with it what to do about the OutlierMode column load jobs add to the summary.
- [ ] `[CapacityTest]`: find the highest load that still meets the limits.

### Slice 5: docs and release

- [x] Docs, NuGet page, package checks, signing.
- [ ] Docs for slices 3 and 4.
- [ ] Release 0.15.8 without a prerelease label.

## Later groups

### G2: realistic traffic

- [ ] Several user types at the same time, each with a share of the traffic.
- [ ] Steps: time each request of a visit on its own; waiting between requests is not timed.
- [ ] Both ways to drive it: new users at a rate, or a fixed number of users.
- [ ] Limits per step.
- [ ] Data per iteration (users, ids) and a context: worker id, iteration number, cancellation token.
- [ ] Settings from the command line or the environment.

The shape, agreed after the spike:

```csharp
[LoadMix]
[LoadTest(TargetRps = 50, RampUpSeconds = 10, DurationSeconds = 60)]
public class ShopVisitors
{
    [User(Share = 3)]
    public async Task ReadsThenComesBack()
    {
        await Load.Step("page", () => Get("/page/1"));
        await Load.Pause(seconds: 1, to: 5);
        await Load.Step("page", () => Get("/page/2"));
    }

    [User(Share = 1)]
    public async Task Searches()
    {
        await Load.Step("search", () => Get("/search?q=shoes"));
        await Load.Step("page", () => Get("/page/7"));
    }
}
```

The summary keeps one row per mix, timed per visit with its pauses. A LoadDotNet table after the summary, also written
as a CSV file, has a row per user type and step, and per user type for the whole visit: count, errors, p50, p90, p99.

What the spike showed (branch `spike/g2-several-methods`, not for merging):

- One case can run every method of the class: BenchmarkDotNet's generated runnable inherits the user's class, so the
  engine binds any of them. A 3:1 share gave 381:121 visits; steps were timed without the pauses between them.
- `[User]` must derive from `[Benchmark]` for BenchmarkDotNet to find a class without a `[Benchmark]` method, and a
  filter from `[LoadMix]` keeps one case per class. To solve when building it: the row is named after the first user
  method unless each `[User]` repeats a description; `--filter` matches the class, not a user method; user methods must
  not run as micro-benchmark cases under another job.
- Step metrics as summary columns grow by three or more per step and show on every other case too, hence the table.

### G3: observe and CI

- [ ] HTTP metrics: status codes, bytes, connect and first-byte times.
- [ ] OpenTelemetry output, JUnit XML, configurable percentiles.
- [ ] Checks with a pass rate, custom metrics, stopping early.

### G4: browsers

- [ ] Playwright users, next to HTTP users, through the per-worker state of slice 3.

### G5: BenchmarkDotNet 0.16

- [ ] A new adapter. Versions follow BenchmarkDotNet's, as `0.16.0-preview.N.M` while it is in preview.

## To decide

- When to release slice 2 as `0.15.8-alpha.2`.
- Whether to read the service's own time from a response header. Subtracting a constant for the network path is not
  planned: it would be wrong for percentiles.

## Decided

- Order: slice 3, then the mix (G2), then slices 4 and 5: the mix builds on per-worker state, and stages should work
  for mixes too.
- State per worker: a `WorkerLocal<T>` field, filled by a `[WorkerSetup]` method that runs once per worker outside
  every measured window. A worker keeps its state from the warmup into the measured phase.
- A call fails without throwing through `Load.Fail("reason")`.
- Reasons for errors: the five most common in the log, the first in a `Top error` summary column.
- `[WorkerSetup]` has no time limit, like BenchmarkDotNet's `[GlobalSetup]`: a setup that never finishes hangs the
  run.
- No backward compatibility while in alpha (see [AGENTS.md](AGENTS.md#compatibility)). A report reader accepts only
  its own format version.
- Once a worker was abandoned in a call, no kept value is disposed and `[GlobalCleanup]` does not run: the call may
  use any of them, even one it reached without a `WorkerLocal`, so no snapshot can tell which are safe. However a
  phase ends, even with an exception, it closes admission and abandons the workers still in a call, so this is the
  only case. `WorkerStates.MayBeInCalls` decides it.
- A report the host cannot read, or a passing case left none of, shows as `report lost` in `Top error`; one the case
  cannot write fails the case, since without it the host has none of the load numbers.
- Kept values are disposed once each: the same object, or equal copies of a struct. A struct that cannot be compared
  is disposed anyway and reported. All are compared before any is disposed.
- Kept values are disposed in the reverse of the order their keys were first kept by any worker, so a value shared by
  workers goes after the values first kept after it, such as each worker's session on a shared connection.
- Reason counts stay bounded (64 per worker); once a worker sees more, the counts are shown as lower bounds (`≥`).
- A mix is declared with attributes, `[LoadMix]` on the class and `[User(Share = n)]` on each visit, not in code; its
  steps show in a LoadDotNet table after the summary, not as summary columns.

- The version is BenchmarkDotNet's: 0.15.8 depends on exactly 0.15.8, and our own fixes add a fourth number.
- .NET 10 only, out of process only, no dependency besides BenchmarkDotNet, and our own latency histogram.
- LoadDotNet changes only the output of load tests, never BenchmarkDotNet's own.
- Features plug in behind stable seams (Open/Closed).
- Strict defaults, each of which can be relaxed: a failed call, a dropped arrival or a stuck worker fails the case.
- A broken limit fails the case in BenchmarkDotNet. The ramp-up is part of the measured window; throughput counts only
  after it.
- No distributed load.
- Mutation testing runs on all of the core for every release, before signing, and weekly on `master`; pull requests
  do not run it, to keep their checks short. Mutants that CI cannot test reliably are skipped with a reason.
