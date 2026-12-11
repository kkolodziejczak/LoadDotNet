# Plan

What LoadDotNet can do, what comes next, and what is not decided yet. Smaller deferred work is in [TODO.md](TODO.md);
how to release is in [AGENTS.md](AGENTS.md). Keep this file current: a finished item moves to "Done" in the same commit.

| Group | Gives you | State |
|---|---|---|
| G1 | Measure one method or endpoint under load | slices 1 to 3 done, 4 started (shapes, timeline), 5 left |
| G2 | Realistic traffic: a mix of user types, steps inside a visit | G2.1 done (mix, steps, pauses), the rest left |
| G3 | Observe and CI: HTTP metrics, OpenTelemetry, JUnit | not started |
| G4 | Browser users (Playwright) | not started |
| G5 | BenchmarkDotNet 0.16 | not started |

## Done

- G1 slice 1: the engine inside BenchmarkDotNet, closed model, latency percentiles, CI. On nuget.org as
  `0.15.8-alpha.1`.
- G1 slice 2: open model (`TargetRps`), ramp-up, limits that fail a case, validation before the run,
  `LoadTests.ExitCode`, docs. On `master`, not on nuget.org yet.
- G2.1: a mix of user types (`[LoadMix]`, `[User(Share = n)]`), steps timed on their own (`Load.Step`), pauses
  timed as none (`Load.Pause`), a steps table after the summary and in `{class}-report-steps.csv`, docs in
  `docs/mixes.md`, the `ShopVisitors` sample. On `master`, not on nuget.org yet.
- G1 slice 4, shapes: load over time in stages (`LoadShape`: ramp, hold, spike, ramp down), named by
  `[LoadTest(Shape = nameof(...))]`, for both models; `Ops/s` over the held stages. On `master`, not on nuget.org yet.
- G1 slice 4, timeline: each second of each load case's window in `{class}-report-timeline.csv` (calls, errors,
  mean latency), written by an exporter the load diagnoser brings, as the steps file is. On its branch, not on
  nuget.org yet.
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

- [x] A load shape in `LoadProfile`: a start level and stages, each a rate or a worker count over time
      (`LoadShape`, `LoadStage`); `ArrivalRate` and `RampUp` are gone, and both models follow the shape.
- [x] Stages: ramp, hold, spike, ramp down, through `[LoadTest(Shape = nameof(...))]` and `[LoadMix(Shape = ...)]`.

How the shape was settled:

- A profile names a member of its class that returns a `LoadShape`, as `[ParamsSource]` names its values: a typed
  builder (`LoadShape.Rate()` or `LoadShape.Workers()`, then `RampTo` and `Hold`), read before the run, with no format
  of our own. `DurationSeconds`, `RampUpSeconds` and `TargetRps` make the same shape for simple profiles.
- Closed model: worker i works while the level is above i, so a ramp from 0 starts worker i of n at i/n of it, as the
  ramp-up did, and a ramp down stops workers after their call. Open model: arrivals follow the rate, one straight
  segment per stage. A worker shape sets the workers; with a rate shape `Workers` is the most calls in flight.
- `Ops/s` and `MinOpsPerSecond` count only the stages that hold a level above zero (the whole window when none does),
  and the warmup holds the shape's first level above zero.
- [x] Per-second timeline as LoadDotNet's own CSV file; BenchmarkDotNet's own output stays unchanged.
- [ ] Equal-size batches of calls for BenchmarkDotNet instead of one measurement, so Error and StdDev show; Mean and
      Ratio stay exact. Decide together with it what to do about the OutlierMode column load jobs add to the summary.
- [ ] `[CapacityTest]`: find the highest load that still meets the limits.

### Slice 5: docs and release

- [x] Docs, NuGet page, package checks, signing.
- [ ] Docs for slices 3 and 4.
- [ ] Release 0.15.8 without a prerelease label.

## Later groups

### G2: realistic traffic

- [x] Several user types at the same time, each with a share of the traffic (G2.1).
- [x] Steps: time each request of a visit on its own; waiting between requests is not timed (G2.1).
- [x] Both ways to drive it: new users at a rate, or a fixed number of users (G2.1: `[LoadMix]` takes every
      `[LoadTest]` setting).
- [ ] Limits per step.
- [ ] Data per iteration (users, ids) and a context: worker id, iteration number, cancellation token.
- [ ] Settings from the command line or the environment.

How G2.1 settled what the spike left open (branch `spike/g2-several-methods`, not for merging):

- `[User]` derives from `[Benchmark]`, so BenchmarkDotNet finds a class without a `[Benchmark]` method. A filter from
  `[LoadMix]` keeps the first `[User]` method's case under each mix job, drops `[User]` methods under other jobs, and
  drops other `[Benchmark]` methods under mix jobs. The engine binds every `[User]` method of the generated runnable,
  which inherits the user's class. BenchmarkDotNet validates with the class's config only, so `[User]` cannot bring a
  validator; it brings a mix profile, `NotInAMix`, and the filter, which keeps that profile only in a class without
  `[LoadMix]`, where its case fails with the reason instead of `[User]` running alone. A mix with no `[User]` method keeps its first `[Benchmark]` method's case, which
  fails with the reason, and a `[GlobalSetup]` or `[GlobalCleanup]` targeting a `[User]` method is refused, since
  BenchmarkDotNet would run it only in that method's case.
- A worker takes up to 100 step names, so a name made from data fails visits instead of filling memory and the
  tables; error reasons are bounded the same way (64 kept). A step that throws fails its visit even if the visit
  catches it, so the steps table and the visits agree. A step's failure follows its own async flow: `Load.Fail` inside
  it fails it and the steps around it, never steps running beside it, whatever the visit did before.
- The row is named `Mix` (the `[User]` attribute's description): BenchmarkDotNet names a case only from its method's
  attribute, so the class's name cannot be used. `--filter` matches the class, not a user method.
- The steps table is printed after the summary by LoadDotNet's diagnoser and written by its exporter, which a summary
  has only when its config has them: a class with `[LoadTest]` or `[LoadMix]` on the class, or for a joined summary
  its first class. The table is also in each case's log, which always shows.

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
- A mix is declared with attributes, `[LoadMix]` on the class and `[User(Share = n)]` on each visit, not in code;
  `[LoadMix]` carries the load settings itself, the same ones as `[LoadTest]` through a shared base class. Its steps
  show in a LoadDotNet table after the summary, not as summary columns.
- A step fails when it throws or when `Load.Fail` is called inside it; it is counted, not timed,
  and the visit fails with it. Each worker picks visits and pauses from its own seeded sequence.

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
