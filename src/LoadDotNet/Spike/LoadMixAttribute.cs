using System.Reflection;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Filters;

namespace LoadDotNet.Spike;

// SPIKE: keeps one BenchmarkDotNet case per mix class, the one of its first [User] method; the engine runs every
// [User] method in it. Load settings still come from [LoadTest] on the class.
[AttributeUsage(AttributeTargets.Class)]
public sealed class LoadMixAttribute : Attribute, IConfigSource
{
    public IConfig Config { get; } = ManualConfig.CreateEmpty().AddFilter(new SimpleFilter(benchmarkCase =>
    {
        var method = benchmarkCase.Descriptor.WorkloadMethod;
        return method.GetCustomAttribute<UserAttribute>() is null || method == Mix.Users(benchmarkCase.Descriptor.Type)[0].Method;
    }));
}
