# Plan

What LoadDotNet can do, what comes next, and what is not decided yet. Smaller deferred work is in [TODO.md](TODO.md);
how to release is in [AGENTS.md](AGENTS.md). Keep this file current: a finished item moves to "Done" in the same commit.

| Group | Gives you | State |
|---|---|---|
| G1 | Measure one method or endpoint under load | slices 1 to 3 done, 4 and 5 left |
| G2 | Realistic traffic: a mix of user types, steps inside a visit | not started |
| G3 | Observe and CI: HTTP metrics, OpenTelemetry, JUnit | not started |
| G4 | Browser users (Playwright) | not started |
| G5 | BenchmarkDotNet 0.16 | not started |

## Done

- G1 slice 1: the engine inside BenchmarkDotNet, closed model, latency percentiles, CI. On nuget.org as
  `0.15.8-alpha.1`.
- G1 slice 2: open model (`TargetRps`), ramp-up, limits that fail a case, validation before the run,
  `LoadTests.ExitCode`, docs. On `master`, not on nuget.org yet.
- G1 slice 3: state per worker (`WorkerLocal<T>`, `[WorkerSetup]`), `Load.Fail`, reasons for errors in the log and a
  `Top error` column, the `SignedInUsers` HTTP sample, docs in `docs/workers.md`. On `feature/slice-3-users`.

## Next: the rest of G1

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

Before building it: a small spike that runs several methods together inside one BenchmarkDotNet case, which is untested.
The proposed shape, not agreed yet:

```csharp
[LoadMix(UsersPerSecond = 50, RampUpSeconds = 10, DurationSeconds = 60)]
public class ShopVisitors
{
    [User(Share = 60)]
    public async Task ReadsThenComesBack()
    {
        await Load.Step("page", () => Get("/page/1"));
        await Load.Pause(seconds: 1, to: 5);
        await Load.Step("page", () => Get("/page/2"));
    }

    [User(Share = 40)]
    public Task ReadsThreePages() => Load.Repeat(3, n => Load.Step("page", () => Get($"/page/{n}")));
}
```

Until then, one benchmark method can pick a visit at random, but its numbers are per visit, waiting included.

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
- No backward compatibility while in alpha (see [AGENTS.md](AGENTS.md#compatibility)).

- The version is BenchmarkDotNet's: 0.15.8 depends on exactly 0.15.8, and our own fixes add a fourth number.
- .NET 10 only, out of process only, no dependency besides BenchmarkDotNet, and our own latency histogram.
- LoadDotNet changes only the output of load tests, never BenchmarkDotNet's own.
- Features plug in behind stable seams (Open/Closed).
- Strict defaults, each of which can be relaxed: a failed call, a dropped arrival or a stuck worker fails the case.
- A broken limit fails the case in BenchmarkDotNet. The ramp-up is part of the measured window; throughput counts only
  after it.
- No distributed load.
- Mutation testing runs after the tests pass. Mutants that CI cannot test reliably are skipped with a reason.
