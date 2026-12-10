namespace LoadDotNet;

/// <summary>
/// Runs [Benchmark] methods under concurrent load as an extra BenchmarkDotNet job, and adds Ops/s, p50, p90, p99,
/// Max, Errors, (open model) Dropped and, when calls failed, Top error columns to the summary; Mean becomes the mean
/// latency of one operation under load.
/// </summary>
/// <remarks>
/// <para>
/// Two load models. Closed, the default: <see cref="LoadProfileAttribute.Workers"/> callers call the method back to back for
/// <see cref="LoadProfileAttribute.DurationSeconds"/>, so a slower service gets fewer calls. Open, with <see cref="LoadProfileAttribute.TargetRps"/>: calls
/// arrive at that rate whether or not earlier ones finished, as users of a service do, and latency counts from when
/// each call was due, so time spent waiting for a free worker shows.
/// </para>
/// <para>
/// On a method it adds a load job for that method; on a class or assembly, for every [Benchmark] method in it.
/// BenchmarkDotNet adds its default job only to classes without any job, so a class-level [LoadTest] replaces the
/// micro-benchmark unless the class also has a job attribute such as [SimpleJob]. Repeat the attribute for several
/// load profiles.
/// </para>
/// <para>
/// A case fails, and <see cref="LoadTests.ExitCode(IEnumerable{BenchmarkDotNet.Reports.Summary})"/> returns 1, when
/// the measured window breaks a limit. By default any failed call, any dropped arrival and any worker stuck in a call
/// past the drain timeout fail the case; <see cref="LoadProfileAttribute.MaxErrorRatio"/>, <see cref="LoadProfileAttribute.MaxDroppedRatio"/> and
/// <see cref="LoadProfileAttribute.AllowAbandonedWorkers"/> relax that, and the Max… and Min… settings add limits. A case without a single
/// successful call always fails: it has no latency to report.
/// </para>
/// </remarks>
/// <example>
/// Closed model, 64 callers for 30 seconds, failing above a p99 of 50 ms or 1 % errors:
/// <code>
/// [Benchmark]
/// [LoadTest(Workers = 64, DurationSeconds = 30, MaxP99Milliseconds = 50, MaxErrorRatio = 0.01)]
/// public async Task GetOrder() =&gt; await client.GetOrderAsync(42);
/// </code>
/// Open model, 2,000 calls per second reached over a 10-second ramp-up, at most 200 in flight:
/// <code>
/// [LoadTest(TargetRps = 2_000, Workers = 200, RampUpSeconds = 10, DurationSeconds = 60, MaxP99Milliseconds = 100)]
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class | AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LoadTestAttribute : LoadProfileAttribute
{
    private protected override bool IsMix => false;
}
