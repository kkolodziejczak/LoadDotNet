# Mixes: several kinds of users, and steps inside a visit

Real traffic is rarely one request repeated. Some users browse, fewer buy, and each visit is several requests with a
pause between them. A mix runs several kinds of users against the service at once, and steps time each request of a
visit on its own.

## A mix

Put `[LoadMix]` on the class and `[User]` on each method that is one visit of a kind of user:

```csharp
using LoadDotNet;

[LoadMix(TargetRps = 20, Workers = 64, RampUpSeconds = 2, DurationSeconds = 60, MaxP99Milliseconds = 1_000)]
public class ShopVisitors
{
    private readonly WorkerLocal<HttpClient> _client = new();

    [WorkerSetup]
    public void CreateClient() => _client.Value = new HttpClient { BaseAddress = new Uri("http://localhost:5080") };

    [User(Share = 3)]
    public async Task Browses()
    {
        await Load.Step("home", () => _client.Value.GetAsync(new Uri("/", UriKind.Relative)));
        await Load.Pause(0.2, 0.5);
        await Load.Step("search", () => _client.Value.GetAsync(new Uri("/search?q=shoes", UriKind.Relative)));
    }

    [User(Share = 1)]
    public async Task Buys()
    {
        await Load.Step("cart", () => _client.Value.GetAsync(new Uri("/cart", UriKind.Relative)));
        await Load.Step("pay", () => _client.Value.PostAsync(new Uri("/pay", UriKind.Relative), null));
    }
}
```

- Each call of a worker is one visit, of a user type picked by `Share`: here three browsing visits for each buying one.
  Each worker picks from its own seeded sequence, so the same mix picks the same visits run after run.
- `[LoadMix]` takes every setting of `[LoadTest]` (see [settings](settings.md)), and each means the same with a visit
  for a call: `TargetRps` is visits per second, `Workers` the visits in flight, `MaxErrorRatio` the share of visits
  allowed to fail. Repeat the attribute for several profiles; the job names start with `Mix-`.
- A `[User]` method is public, takes no parameters and returns `Task` or `ValueTask` (or their generic forms), so its
  steps can be awaited. `Share` is from 1, the default, to 1,000,000. A visit counts as one operation, so
  `OperationsPerInvoke` stays 1.
- `[WorkerSetup]`, `WorkerLocal<T>`, `[GlobalSetup]` and `[Params]` work as in any load test. A worker is not tied
  to one user type: it makes whichever visit comes next. For the same reason, `[GlobalSetup]` and `[GlobalCleanup]`
  serve the whole mix: one with a `Target` that names a `[User]` method is refused.
- Give the open model enough workers for the visits in flight, pauses included: 20 visits a second that take about
  half a second keep about 10 workers busy.

## Steps

`Load.Step(name, step)` runs one step of a visit and times it on its own:

```csharp
await Load.Step("checkout", async () =>
{
    using var response = await client.PostAsync(checkoutUri, cart);
    if (!response.IsSuccessStatusCode) Load.Fail($"HTTP {(int)response.StatusCode}");
});
```

- It returns what the step returned, and throws what it threw.
- A step fails when it throws, or when `Load.Fail` is called inside it, as above; a `Load.Fail` after the step
  returns fails the visit but not the step. A failed step is counted, not timed, and its visit fails with it, even when
  the visit catches what it threw. Steps around it fail with it; steps before, after and beside it count as they
  ended.
- Steps with the same name count together within a user type, whether taken twice in one visit or in different
  visits; each user type has its own rows. Name a step by what it does, such as `GET /orders/{id}`, not by its data: a
  worker takes up to 100 names, and a step with one more fails its visit without running.
- Steps work in any load test, not only a mix: a `[LoadTest]` method that takes steps gets a steps table too.
- Outside a load test's worker, as in a micro-benchmark job, a step just runs.

## Pauses

`Load.Pause(seconds, to)` waits as a user does between steps, for a time picked at random between the two; give the
same number twice for a fixed wait. A pause is timed as no step, but it is part of the visit: the visit's latency
includes it, and a visit still pausing when the window ends is waited for like any other call, up to
`DrainTimeoutSeconds`. Outside a load test's worker, as in a micro-benchmark job, a pause returns at once.

## Reading a mix

The summary has one row for the mix, named `Mix`, and its numbers are per visit, pauses included:

| Method | Mean     | Ops/s | p50      | p90      | p99      | Max      | Errors |
|------- |---------:|------:|---------:|---------:|---------:|---------:|-------:|
| Mix    | 289.2 ms |    20 | 348.1 ms | 497.0 ms | 531.3 ms | 531.3 ms |      - |

After the summary, a steps table has a row for each user type's whole visits, `(visit)`, and one for each step it
took:

```
// * LoadDotNet steps: ShopVisitors.Mix: Mix-20rps-64w-2s-ramp *
| User    | Step    | Count | Errors |        p50 |        p90 |        p99 |
|---------|---------|------:|-------:|-----------:|-----------:|-----------:|
| Browses | (visit) |   135 |      - | 387.973 ms | 507.511 ms | 531.305 ms |
| Browses | home    |   135 |      - | 164.863 µs |   1.253 ms |   1.458 ms |
| Browses | search  |   135 |      - |  30.933 ms |  31.457 ms |  33.161 ms |
| Buys    | (visit) |    45 |      - | 589.823 µs |   1.679 ms |   4.014 ms |
| Buys    | sign in |    45 |      - | 376.831 µs |   1.499 ms |   3.748 ms |
| Buys    | order   |    45 |      - | 183.295 µs | 288.767 µs |   461.5 µs |
```

- `Errors` reads `-` for none; the percentiles of a row where nothing succeeded read `NA`.
- The same table is in the log as each case ends, and in `{class}-report-steps.csv` next to BenchmarkDotNet's
  reports, with latencies in nanoseconds, for a CI job to read.
- The table and the CSV file come with the summary of a class that has `[LoadTest]` or `[LoadMix]` on the class. A
  summary of a class with `[LoadTest]` only on its methods, or a joined summary (`--join`) whose first class has
  neither, has no LoadDotNet output after it; the table is still in the log.

## Filtering and other jobs

BenchmarkDotNet sees the mix as the case of its first `[User]` method, so filter by the class:
`--filter *ShopVisitors*`. A `[User]` method never runs alone, nor under another job of the class such as
`[SimpleJob]`; other `[Benchmark]` methods of the class run under those jobs, never in the mix. A class with `[User]`
methods but no `[LoadMix]` gets one row, under the job `NotInAMix`, which fails with the reason before any of its code
runs.
