using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;

namespace LoadDotNet.Validation;

/// <summary>[IterationSetup] and [IterationCleanup] run around each measured iteration; under concurrent load there is none.</summary>
internal static class IterationHooks
{
    public const string Problem = "has [IterationSetup] or [IterationCleanup], which cannot run between concurrent calls; use [GlobalSetup] and [GlobalCleanup].";

    /// <summary>
    /// Benchmark process side. BenchmarkDotNet 0.15 passes the user's method as a method group when there is one,
    /// and an empty lambda otherwise.
    /// </summary>
    public static bool AreUsedBy(EngineParameters parameters) =>
        parameters.IterationSetupAction?.Method.IsDefined(typeof(IterationSetupAttribute), inherit: true) == true
        || parameters.IterationCleanupAction?.Method.IsDefined(typeof(IterationCleanupAttribute), inherit: true) == true;
}
