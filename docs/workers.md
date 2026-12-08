# Workers: their own state and failed calls

Every worker of a load job calls the same benchmark instance. A field on the class is shared by all of them, which is
right for a cache under test but wrong for a login, a session, or a client with its own cookies. LoadDotNet gives each
worker a place of its own, and lets a call report an error answer without throwing.

## State per worker

Declare a `WorkerLocal<T>` field, fill it in a `[WorkerSetup]` method, and read it in the benchmark:

```csharp
using BenchmarkDotNet.Attributes;
using LoadDotNet;

[LoadTest(Workers = 16, DurationSeconds = 30)]
public class Shop
{
    private readonly WorkerLocal<HttpClient> _client = new();

    [WorkerSetup]
    public async Task LogIn()
    {
        var client = new HttpClient { BaseAddress = new Uri("http://localhost:5080") };
        var token = await client.GetStringAsync(new Uri("/login", UriKind.Relative));
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        _client.Value = client;
    }

    [Benchmark]
    public async Task GetCart()
    {
        using var response = await _client.Value.GetAsync(new Uri("/cart", UriKind.Relative));
        response.EnsureSuccessStatusCode();
    }
}
```

- `[WorkerSetup]` runs once per worker, for all workers at once, after `[GlobalSetup]` and before the warmup. It runs
  outside every measured window, so a slow login is never timed.
- A worker keeps what it set up from the warmup into the measured phase.
- A class has at most one `[WorkerSetup]` method. It must be public, not static and not generic, take no parameters,
  and return `Task`, `ValueTask` or `void`; not `async void`, which cannot be waited for. Anything else is reported
  before the run, and the case fails.
- Like `[GlobalSetup]`, a setup has no time limit: one that never finishes, such as a login that never answers, hangs
  the run.
- A setup that throws, or calls `Load.Fail`, fails the case. The log says why:
  `LoadDotNet: [WorkerSetup] failed, so the case has no result: 16 × HttpRequestException: Connection refused`.
- When the case ends, before `[GlobalCleanup]`, LoadDotNet disposes every value still kept that is `IDisposable` or
  `IAsyncDisposable`, once however many workers keep it; equal copies of a struct count as one. Values go in the
  reverse of the order their `WorkerLocal` fields were first set, by any worker, so a session built on a connection is
  disposed before the connection, even when the workers share the connection.
  It does so when the case fails too. A value that throws, or a struct whose comparison throws, is reported and fails
  the case; the others are still disposed. Do not keep a value there that something else still uses after that. A
  value you replace by setting `Value` again is no longer kept: dispose it yourself.
- A worker stuck in a call past `DrainTimeoutSeconds` keeps its state, since the call may still use it. Its call may
  use any value, its own or another worker's, so once a worker may still be inside a call, as after a stuck worker or
  a phase that ended with an exception, no value is disposed, and the log says so. When `AllowAbandonedWorkers` lets
  the case go on, the next phase gets a new worker in its place, set up again.

`WorkerLocal<T>.Value` exists only for a load job's workers. Reading it in a micro-benchmark job or in `[GlobalSetup]`
throws, and so does reading it before the worker set it. Micro-benchmark jobs do not run `[WorkerSetup]`.

A worker's values belong to its setup and its calls. Code they start that runs on after them, or alongside them, must
not set them, and must not call `Load.Fail`: a reason given after the call returned is counted against the worker's
next call.

## Failing a call without throwing

An error answer is not always an exception: an HTTP client returns a 503 as a normal response. Mark such a call failed
with `Load.Fail`:

```csharp
[Benchmark]
public async Task GetOrder()
{
    using var response = await _client.Value.GetAsync(new Uri("/orders/42", UriKind.Relative));
    if (!response.IsSuccessStatusCode) Load.Fail($"HTTP {(int)response.StatusCode}");
}
```

The call counts as an error with that reason and is not timed, as if it had thrown, but it runs on to its end. The
first reason a call gives is the one counted, even if the call then throws. Errors count against `MaxErrorRatio` (see
[Limits and CI](limits-and-ci.md)) and are grouped by reason in the log and the `Top error` column (see
[Reading results](reading-results.md)).

Outside a load job's worker, such as in a micro-benchmark job, `Load.Fail` throws an `InvalidOperationException` whose
message starts with the reason, so the failure still shows. A reason without text, only white space or control
characters, throws an `ArgumentException`, inside a worker or not.
