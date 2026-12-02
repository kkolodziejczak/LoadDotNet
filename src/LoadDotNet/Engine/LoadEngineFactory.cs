using System.ComponentModel;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using LoadDotNet.Configuration;
using LoadDotNet.Transport;
using LoadDotNet.Validation;

namespace LoadDotNet.Engine;

/// <summary>
/// Creates the load engine in the benchmark process. Public only because BenchmarkDotNet's generated code
/// instantiates it; jobs get it through <see cref="LoadTestAttribute"/>.
/// </summary>
/// <remarks>
/// On the host, each load job's factory also carries that job's settings: the engine factory is a job
/// characteristic that survives BenchmarkDotNet's job copies, and the diagnoser reads the settings from it.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class LoadEngineFactory : IEngineFactory
{
    /// <summary>The factory BenchmarkDotNet's generated code creates in the benchmark process.</summary>
    public LoadEngineFactory()
    {
    }

    internal LoadEngineFactory(LoadTestSettings settings) => Settings = settings;

    /// <summary>The settings of the job this factory belongs to; host side only.</summary>
    internal LoadTestSettings? Settings { get; }

    /// <summary>
    /// Runs [GlobalSetup] and returns the engine, as BenchmarkDotNet 0.15's own factory does; skips it for settings
    /// that cannot run, which the engine then reports without having touched the code under test.
    /// </summary>
    public IEngine CreateReadyToRun(EngineParameters engineParameters)
    {
        ArgumentNullException.ThrowIfNull(engineParameters);
        var runnable = ProcessChannel.TryReadSettings(out var settings, out _) && !settings.Problems().Any()
            && !IterationHooks.AreUsedBy(engineParameters);
        if (runnable) engineParameters.GlobalSetupAction?.Invoke();
        return new LoadEngine(engineParameters, globalSetupRan: runnable);
    }

    /// <summary>
    /// The job's settings as the attribute spells them. BenchmarkDotNet tells jobs apart by how their characteristics
    /// print, so this keeps two profiles with the same name but different settings from being merged into one job,
    /// and shows what a load job runs in the summary's EngineFactory column.
    /// </summary>
    public override string ToString() => Settings?.Describe() ?? "LoadDotNet";

    /// <summary>The settings a job carries; null for jobs that are not load jobs.</summary>
    internal static LoadTestSettings? SettingsOf(Job job) =>
        job.HasValue(InfrastructureMode.EngineFactoryCharacteristic) && job.Infrastructure.EngineFactory is LoadEngineFactory factory
            ? factory.Settings
            : null;
}
