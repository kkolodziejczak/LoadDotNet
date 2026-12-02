using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using LoadDotNet.Configuration;
using LoadDotNet.Engine;
using LoadDotNet.Reporting;
using Perfolizer.Mathematics.OutlierDetection;

namespace LoadDotNet;

/// <summary>
/// Runs [Benchmark] methods under concurrent load as an extra BenchmarkDotNet job: <see cref="Workers"/> callers
/// call the method back to back for <see cref="DurationSeconds"/>. The summary gets Ops/s, p50, p90, p99, Max and
/// Errors columns, and Mean becomes the mean latency of one operation under load.
/// </summary>
/// <remarks>
/// <para>
/// On a method it adds a load job for that method; on a class or assembly, for every [Benchmark] method in it.
/// BenchmarkDotNet adds its default job only to classes without any job, so a class-level [LoadTest] replaces the
/// micro-benchmark unless the class also has a job attribute such as [SimpleJob]. Repeat the attribute for several
/// load profiles.
/// </para>
/// <para>
/// A case fails, and <see cref="LoadTests.ExitCode(IEnumerable{BenchmarkDotNet.Reports.Summary})"/> returns 1, when
/// the measured window breaks a limit. By default any failed call and any worker stuck in a call past the drain
/// timeout fail the case; <see cref="MaxErrorRatio"/> and <see cref="AllowAbandonedWorkers"/> relax that, and the
/// Max… and Min… settings add limits. A case without a single successful call always fails: it has no latency.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [Benchmark]
/// [LoadTest(Workers = 64, DurationSeconds = 30, MaxP99Milliseconds = 50, MaxErrorRatio = 0.01)]
/// public async Task GetOrder() =&gt; await client.GetOrderAsync(42);
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class | AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LoadTestAttribute : Attribute, IConfigSource
{
    /// <summary>Concurrent callers. 0, the default, means one per logical processor.</summary>
    public int Workers { get; set; }

    /// <summary>Length of the measured window, in seconds: from 0.001 to 86,400. Default 10.</summary>
    public double DurationSeconds { get; set; } = LoadTestSettings.Default.DurationSeconds;

    /// <summary>
    /// Length of the warmup under the same load, in seconds; its results are discarded. 0 skips it. Default 2.
    /// </summary>
    public double WarmupSeconds { get; set; } = LoadTestSettings.Default.WarmupSeconds;

    /// <summary>
    /// How long to wait, in seconds, for calls still running when the window ends. A worker still inside a call after
    /// that is abandoned and fails the case (see <see cref="AllowAbandonedWorkers"/>). Default 10.
    /// </summary>
    public double DrainTimeoutSeconds { get; set; } = LoadTestSettings.Default.DrainTimeoutSeconds;

    /// <summary>
    /// Seconds at the start of the window over which the workers start one after another, evenly spaced, instead of
    /// all at once. Latency and errors count the ramp-up; Ops/s and <see cref="MinOpsPerSecond"/> count only the time
    /// after it. The warmup runs at full load. From 0, the default, to less than <see cref="DurationSeconds"/>.
    /// </summary>
    public double RampUpSeconds { get; set; }

    /// <summary>Fails the case when the median latency of the successful calls exceeds this many milliseconds. 0, the default, sets no limit.</summary>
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
    /// When true, a worker still inside a call after <see cref="DrainTimeoutSeconds"/> no longer fails the case: the
    /// result leaves that worker's calls out, so it looks better than the truth, and [GlobalCleanup] is still skipped.
    /// Default false.
    /// </summary>
    public bool AllowAbandonedWorkers { get; set; }

    /// <summary>
    /// Name of the job in the summary. Default: "Load-{workers}w", plus each timing setting that differs from its
    /// default. Two profiles of the same method need different names when their settings differ.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>The load job and the diagnoser that reports its results.</summary>
    public IConfig Config
    {
        get
        {
            var settings = Settings();
            var job = new Job(Name ?? settings.DefaultJobName())
                .WithEngineFactory(new LoadEngineFactory(settings))
                .WithOutlierMode(OutlierMode.DontRemove)
                .Freeze();
            return ManualConfig.CreateEmpty().AddJob(job).AddDiagnoser(LoadDiagnoser.Instance);
        }
    }

    private LoadTestSettings Settings() => new()
    {
        Workers = Workers == 0 ? Environment.ProcessorCount : Workers,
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
        AllowAbandonedWorkers = AllowAbandonedWorkers,
    };
}
