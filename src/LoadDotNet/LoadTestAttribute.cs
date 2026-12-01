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
/// On a method it adds a load job for that method; on a class or assembly, for every [Benchmark] method in it.
/// BenchmarkDotNet adds its default job only to classes without any job, so a class-level [LoadTest] replaces the
/// micro-benchmark unless the class also has a job attribute such as [SimpleJob]. Repeat the attribute for several
/// load profiles.
/// </remarks>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class | AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class LoadTestAttribute : Attribute, IConfigSource
{
    /// <summary>Concurrent callers. 0, the default, means one per logical processor.</summary>
    public int Workers { get; set; }

    /// <summary>Length of the measured window, in seconds. Default 10.</summary>
    public double DurationSeconds { get; set; } = 10;

    /// <summary>Length of the warmup under the same load, in seconds; its results are discarded. Default 2.</summary>
    public double WarmupSeconds { get; set; } = 2;

    /// <summary>
    /// How long to wait, in seconds, for calls still running when the window ends. Workers still inside a call
    /// after that are abandoned and [GlobalCleanup] is skipped. Default 10.
    /// </summary>
    public double DrainTimeoutSeconds { get; set; } = 10;

    /// <summary>Name of the job in the summary. Default: "Load-{workers}w", plus each setting that differs from its default.</summary>
    public string? Name { get; set; }

    /// <summary>The load job and the diagnoser that reports its results.</summary>
    public IConfig Config
    {
        get
        {
            var settings = new LoadTestSettings(Workers > 0 ? Workers : Environment.ProcessorCount, DurationSeconds, WarmupSeconds, DrainTimeoutSeconds);
            var job = new Job(Name ?? settings.DefaultJobName())
                .WithEngineFactory(new LoadEngineFactory(settings))
                .WithLaunchCount(1)
                .WithOutlierMode(OutlierMode.DontRemove)
                .Freeze();
            return ManualConfig.CreateEmpty().AddJob(job).AddDiagnoser(LoadDiagnoser.Instance);
        }
    }
}
