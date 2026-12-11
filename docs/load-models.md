# Load models

LoadDotNet supports two ways to drive traffic: a closed model (the default) and an open model (when `TargetRps > 0`). Picking the right one depends on whether you want to push the target as fast as it can go or hold a fixed arrival rate.

## Closed vs open model

In the **closed model**, `Workers` callers invoke your benchmark method back to back for `DurationSeconds`. As soon as a call finishes, that worker starts the next one. If the code or service slows down, the callers wait longer between calls and the overall rate drops. That makes the closed model a good fit for finding headroom and testing contention, such as running a cache, lock, or endpoint with 8, 16, and 64 callers to see where throughput flattens out and tail latency jumps.

In the **open model**, you set `TargetRps` to the number of calls per second you want to offer. Arrivals follow that schedule whether or not earlier calls have finished, the way independent users hit an API. Use the open model when you have a traffic target and want to verify that latency and error rates stay within budget at that rate.

## What `Workers` means in each model

`Workers` defaults to `0`, which uses one worker per logical processor (`Environment.ProcessorCount`). Its role changes with the model:

- In the closed model, `Workers` is the exact concurrency level. Eight workers means eight calls running side by side for the whole window.
- In the open model, `Workers` is the maximum number of calls allowed in flight at once. Set it high enough for your target rate and expected latency, with room for spikes. For example, at 2,000 requests/s and 10 ms latency you average 20 calls in flight, so setting `Workers = 200` leaves headroom before requests have to wait.

How a worker executes depends on your benchmark signature. Synchronous methods each get a dedicated thread. `Task`, `Task<T>`, `ValueTask`, and `ValueTask<T>` methods are awaited on the .NET thread pool. `IAsyncEnumerable<T>` is rejected.

## Ramp-up

By default, the measured window starts at full load right away. If you set `RampUpSeconds` (must be less than `DurationSeconds`), load builds up over the start of the measured window instead:

- In the closed model, workers start one after another, evenly spaced across the ramp-up (worker `i` of `n` starts at `i/n` of `RampUpSeconds`).
- In the open model, the arrival rate rises linearly from `0` to `TargetRps`.

Latency percentiles and `Errors` cover the entire measured window, ramp-up included. `Ops/s` and `MinOpsPerSecond` measure only the steady period after the ramp-up finishes, so a ramp-up does not drag down your reported throughput.

Warmup (`WarmupSeconds`, default `2`) runs at full load with no ramp-up (a [shape](#load-over-time-shapes) holds its first level instead), and its results are discarded. Its job is to warm up the JIT and connection pools before measurement starts.

## Load over time: shapes

For load that changes during the run, such as a spike or a ramp down, give the profile a `Shape`: the name of a member of the class that returns a `LoadShape`, the way `[ParamsSource]` names its values.

```csharp
using LoadDotNet.Core.Running; // LoadShape

[LoadTest(Shape = nameof(Spike), Workers = 600, MaxP99Milliseconds = 500)]
public Task Checkout() => _client.PostAsync(_checkout, _cart);

public static LoadShape Spike => LoadShape.Rate()
    .RampTo(100, TimeSpan.FromSeconds(30))  // ramp up to 100 calls/s
    .Hold(TimeSpan.FromSeconds(60))         // hold 100 calls/s
    .RampTo(500, TimeSpan.FromSeconds(10))  // spike to 500 calls/s
    .RampTo(0, TimeSpan.FromSeconds(30));   // ramp down
```

- `LoadShape.Rate()` is the open model: the level is calls per second, and `Workers` is the most calls in flight.
- `LoadShape.Workers()` is the closed model: the level is how many workers call back to back. Worker `i` works while the level is above `i`: on a ramp up it starts as the level reaches `i`, on a ramp down it finishes its call and stops. The shape sets the workers, so leave out `Workers`.
- Both start at `0`, or at the level you pass: `LoadShape.Workers(50).Hold(TimeSpan.FromMinutes(5))` is 50 workers from the start.
- Each `RampTo` moves the level in a straight line to its target; `Hold` keeps it. The stages add up to the measured window, so `DurationSeconds`, `RampUpSeconds` and `TargetRps` do not apply.
- The member can be a property, field or method, static or not. It is read before the run, with the case's `[Params]` set, so a shape can use them; a shape that cannot run fails its case with the reason.

Latency and `Errors` cover the whole window. `Ops/s` and `MinOpsPerSecond` count only the stages that hold a level above zero, since a ramp or a spike says nothing about the load the service can carry; a shape that never holds is measured over its whole window. The warmup holds the shape's first level above zero for `WarmupSeconds`.

## The queue and dropped arrivals

In the open model, one dedicated pacer thread schedules every arrival. It sleeps using a high-resolution timer on Windows (a timed wait on other operating systems), spins through the last millisecond, and releases each call 100 µs before its due time. The worker that picks it up spins until the exact due time, which hides thread wake-up delay.

When every worker is busy, due calls wait in a bounded queue until a worker frees up. By default (`MaxQueue = 0`), the queue holds the larger of `Workers` and 10 ms worth of arrivals (plus extra slots for calls released 100 µs early, so the lead time never causes a drop). You can override the queue capacity with `MaxQueue`.

If a call is due while all workers are busy and the queue is full, LoadDotNet drops that arrival and increments the `Dropped` counter instead of blocking the pacer. Arrivals the pacer could not offer in time, and those still queued when the drain timeout ends the phase, count as dropped too. A dropped arrival means your machine or your `Workers` cap could not even offer the requested `TargetRps`. By default (`MaxDroppedRatio = 0`), any dropped arrival fails the case. Rather than raising `MaxDroppedRatio`, the usual fix is to increase `Workers` (or `MaxQueue` for short pauses) so the rate is actually offered.

## Why latency counts from the due time

In the open model, a call's latency is measured from when the call was scheduled to arrive, not when a worker finally started running it.

Suppose your service stalls for 50 ms while arrivals keep coming in at 2,000 calls/s. Calls sit in the queue waiting for a worker. If a tool only timed the execution after a worker picked a call up, that 50 ms wait would vanish from the latency percentiles, a measurement bug known as coordinated omission. Counting from the due time includes queue wait in `Mean`, `p50`, `p90`, `p99`, and `Max`, so tail latency reflects what a caller actually experienced.

See the [settings reference](settings.md) for all property ranges, or [limits and CI](limits-and-ci.md) for how dropped arrivals and limits fail a run.
