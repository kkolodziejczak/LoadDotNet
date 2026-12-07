using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A base class marks a fine [WorkerSetup]; the class under load overrides it with async void.</summary>
public abstract class SignsInOnce
{
    [WorkerSetup]
    public virtual void LogIn()
    {
    }
}

[LoadTest(Workers = 1, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class OverridesItsSetupWithAsyncVoid : SignsInOnce
{
    public override async void LogIn() => await Task.Yield();

    [Benchmark]
    public void CallsAfterAnAsyncVoidOverride()
    {
    }
}
