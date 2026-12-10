using BenchmarkDotNet.Filters;
using BenchmarkDotNet.Running;
using LoadDotNet.Engine;

namespace LoadDotNet.Mixes;

/// <summary>
/// Makes a [LoadMix] class one case per mix profile. BenchmarkDotNet makes a case for every [User] method under every
/// job of the class; under a mix job only the first [User] method's case stays, and runs them all, while [User]
/// methods never run under the class's other jobs, and other [Benchmark] methods never under a mix job.
/// </summary>
internal sealed class MixFilter : IFilter
{
    private MixFilter()
    {
    }

    public static MixFilter Instance { get; } = new();

    public bool Predicate(BenchmarkCase benchmarkCase)
    {
        var method = benchmarkCase.Descriptor.WorkloadMethod;
        if (LoadEngineFactory.SettingsOf(benchmarkCase.Job) is not { IsMix: true }) return !MixUsers.IsUser(method);
        return MixUsers.Of(benchmarkCase.Descriptor.Type) is [var first, ..] && first.Method.HasSameMetadataDefinitionAs(method);
    }
}
