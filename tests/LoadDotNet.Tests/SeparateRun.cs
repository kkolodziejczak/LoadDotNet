using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace LoadDotNet.Tests;

/// <summary>A BenchmarkDotNet run of one class on its own, for outcomes that concern the whole run.</summary>
internal sealed class SeparateRun
{
    private SeparateRun(Summary summary, string log)
    {
        Summary = summary;
        Log = log;
    }

    public Summary Summary { get; }

    /// <summary>BenchmarkDotNet's console output.</summary>
    public string Log { get; }

    public static SeparateRun Of(Type benchmarks)
    {
        var artifacts = Path.Combine(Path.GetTempPath(), $"loaddotnet-tests-{Guid.NewGuid():N}");
        var log = new AccumulationLogger();
        try
        {
            var config = ManualConfig.CreateEmpty()
                .AddLogger(log)
                .WithArtifactsPath(artifacts)
                .WithOptions(ConfigOptions.DisableOptimizationsValidator);
            return new SeparateRun(BenchmarkRunner.Run(benchmarks, config), log.GetLog());
        }
        finally
        {
            if (Directory.Exists(artifacts)) Directory.Delete(artifacts, recursive: true);
        }
    }
}
