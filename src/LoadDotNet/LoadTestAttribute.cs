using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using LoadDotNet.Configuration;
using LoadDotNet.Engine;
using LoadDotNet.Reporting;
using Perfolizer.Mathematics.OutlierDetection;

namespace LoadDotNet;

/// <summary>
/// Runs [Benchmark] methods under concurrent load as an extra BenchmarkDotNet job, and adds Ops/s, p50, p90, p99,
/// Max, Errors, (open model) Dropped and, when calls failed, Top error columns to the summary; Mean becomes the mean
/// latency of one operation under load.
/// </summary>
/// <remarks>
/// <para>
/// Two load models. Closed, the default: <see cref="Workers"/> callers call the method back to back for
/// <see cref="DurationSeconds"/>, so a slower service gets fewer calls. Open, with <see cref="TargetRps"/>: calls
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
/// past the drain timeout fail the case; <see cref="MaxErrorRatio"/>, <see cref="MaxDroppedRatio"/> and
/// <see cref="AllowAbandonedWorkers"/> relax that, and the Max… and Min… settings add limits. A case without a single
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
public sealed class LoadTestAttribute : Attribute, IConfigSource
{
    /// <summary>
    /// Concurrent callers. With <see cref="TargetRps"/>, the most calls in flight at once: give it room, since a call
    /// that finds every worker busy waits in the queue, and one that finds the queue full is dropped. 0, the default,
    /// means one per logical processor. At most 100,000.
    /// </summary>
    public int Workers { get; set; }

    /// <summary>
    /// Open model: calls per second, offered whether or not earlier calls have finished. 0, the default, is the closed
    /// model: workers call back to back. At most 10,000,000.
    /// </summary>
    public double TargetRps { get; set; }

    /// <summary>
    /// Open model: how many due calls may wait for a free worker; the next one is dropped and counted (see
    /// <see cref="MaxDroppedRatio"/>). 0, the default, allows the larger of <see cref="Workers"/> and 10 ms of
    /// arrivals, which absorbs a short pause without drops. Either way the queue has room on top for the calls released
    /// 100 µs early (1 at 10,000 calls per second). At most 10,000,000.
    /// </summary>
    public int MaxQueue { get; set; }

    /// <summary>Length of the measured window, in seconds: from 0.001 to 86,400. Default 10.</summary>
    public double DurationSeconds { get; set; } = LoadTestSettings.Default.DurationSeconds;

    /// <summary>
    /// Length of the warmup under the same load, in seconds; its results are discarded. It runs at full load, without
    /// the ramp-up. 0 skips it. Default 2.
    /// </summary>
    public double WarmupSeconds { get; set; } = LoadTestSettings.Default.WarmupSeconds;

    /// <summary>
    /// How long to wait, in seconds, for calls still running when the window ends. A worker still inside a call after
    /// that is abandoned and fails the case (see <see cref="AllowAbandonedWorkers"/>). Default 10.
    /// </summary>
    public double DrainTimeoutSeconds { get; set; } = LoadTestSettings.Default.DrainTimeoutSeconds;

    /// <summary>
    /// Seconds at the start of the window over which the load builds up instead of starting at full strength. Closed
    /// model: the workers start one after another, evenly spaced. Open model: the rate rises linearly from 0 to
    /// <see cref="TargetRps"/>. Latency and errors count the ramp-up; Ops/s and <see cref="MinOpsPerSecond"/> count only
    /// the time after it. From 0, the default, to less than <see cref="DurationSeconds"/>.
    /// </summary>
    public double RampUpSeconds { get; set; }

    /// <summary>
    /// Fails the case when the median latency of the successful calls exceeds this many milliseconds. Like the other
    /// latency limits it is compared with the value the summary shows, which reads up to 0.8 % high. 0, the default,
    /// sets no limit; otherwise from 0.0001 (100 ns).
    /// </summary>
    public double MaxP50Milliseconds { get; set; }

    /// <summary>Fails the case when the 90th percentile latency exceeds this many milliseconds. 0, the default, sets no limit.</summary>
    public double MaxP90Milliseconds { get; set; }

    /// <summary>Fails the case when the 99th percentile latency exceeds this many milliseconds. 0, the default, sets no limit.</summary>
    public double MaxP99Milliseconds { get; set; }

    /// <summary>Fails the case when the slowest successful call took longer than this many milliseconds. 0, the default, sets no limit.</summary>
    public double MaxLatencyMilliseconds { get; set; }

    /// <summary>
    /// Fails the case when fewer operations per second than this ran across all workers after the ramp-up, failed
    /// calls included. 0, the default, sets no limit.
    /// </summary>
    public double MinOpsPerSecond { get; set; }

    /// <summary>
    /// The share of calls allowed to fail, from 0 to 1: 0.01 allows 1 %. 0, the default, fails the case on the first
    /// failed call; 1 never fails it for errors.
    /// </summary>
    public double MaxErrorRatio { get; set; }

    /// <summary>
    /// Open model: the share of arrivals allowed to be dropped, from 0 to 1. A dropped arrival means the target rate
    /// was not offered: every worker was busy and the queue was
    /// full, this machine could not offer the rate, or the drain timeout ended the phase first. 0, the default, fails the case on the first one;
    /// raise <see cref="Workers"/> or <see cref="MaxQueue"/> to keep up instead.
    /// </summary>
    public double MaxDroppedRatio { get; set; }

    /// <summary>
    /// When true, a worker still inside a call after <see cref="DrainTimeoutSeconds"/> no longer fails the case: the
    /// result leaves that worker's calls out, so it looks better than the truth, and [GlobalCleanup] is still skipped.
    /// A worker stuck in the warmup stays in its call while the measured phase runs.
    /// Default false.
    /// </summary>
    public bool AllowAbandonedWorkers { get; set; }

    /// <summary>
    /// Name of the job in the summary. Default: "Load-{workers}w", or "Load-{rate}rps-{workers}w" for the open model,
    /// plus each timing setting that differs from its default. Two profiles of the same method need different names
    /// when their settings differ.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>The load job, the diagnoser that reports its results, and the column with the most common reason for errors.</summary>
    public IConfig Config
    {
        get
        {
            var settings = Settings();
            var job = new Job(Name ?? settings.DefaultJobName())
                .WithEngineFactory(new LoadEngineFactory(settings))
                .WithOutlierMode(OutlierMode.DontRemove)
                .Freeze();
            return ManualConfig.CreateEmpty().AddJob(job).AddDiagnoser(LoadDiagnoser.Instance).AddColumn(TopErrorColumn.Instance);
        }
    }

    private LoadTestSettings Settings() => new()
    {
        Workers = Workers == 0 ? Environment.ProcessorCount : Workers,
        TargetRps = TargetRps,
        MaxQueue = MaxQueue,
        DurationSeconds = DurationSeconds,
        WarmupSeconds = WarmupSeconds,
        DrainTimeoutSeconds = DrainTimeoutSeconds,
        RampUpSeconds = RampUpSeconds,
        MaxP50Milliseconds = MaxP50Milliseconds,
        MaxP90Milliseconds = MaxP90Milliseconds,
        MaxP99Milliseconds = MaxP99Milliseconds,
        MaxLatencyMilliseconds = MaxLatencyMilliseconds,
        MinOpsPerSecond = MinOpsPerSecond,
        MaxErrorRatio = MaxErrorRatio,
        MaxDroppedRatio = MaxDroppedRatio,
        AllowAbandonedWorkers = AllowAbandonedWorkers,
    };
}
