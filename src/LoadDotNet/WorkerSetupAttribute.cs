namespace LoadDotNet;

/// <summary>
/// Marks the method that sets up each worker of a load job, such as logging in or creating the worker's own client,
/// and keeps what it made in <see cref="WorkerLocal{T}"/> fields. It runs once per worker, for all workers at once,
/// after [GlobalSetup] and before the warmup, outside every measured window, so it is never timed. A worker keeps what
/// it set up from the warmup into the measured phase. Micro-benchmark jobs do not run it.
/// </summary>
/// <remarks>
/// A class has at most one. It must be public, not static and not generic, take no parameters, and return Task,
/// ValueTask or void; not async void, which cannot be waited for. A setup fails as a call does, by throwing or through
/// <see cref="Load.Fail(string)"/>, and a failed setup fails the case. A worker stuck in a call past the drain timeout
/// keeps its state; the next phase gets a new worker in its place, set up again.
/// </remarks>
/// <example>
/// <code>
/// private readonly WorkerLocal&lt;HttpClient&gt; _client = new();
///
/// [WorkerSetup]
/// public async Task LogIn()
/// {
///     var client = new HttpClient { BaseAddress = new Uri("http://localhost:5080") };
///     var token = await client.GetStringAsync("/login");
///     client.DefaultRequestHeaders.Authorization = new("Bearer", token);
///     _client.Value = client;
/// }
///
/// [Benchmark]
/// public Task GetOrder() => _client.Value.GetStringAsync("/orders/42");
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class WorkerSetupAttribute : Attribute;
