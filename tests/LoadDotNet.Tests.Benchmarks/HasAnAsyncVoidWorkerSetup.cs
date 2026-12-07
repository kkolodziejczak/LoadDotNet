using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>An async void [WorkerSetup], which returns at its first await, before its setup is done.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.5, WarmupSeconds = 0)]
public class HasAnAsyncVoidWorkerSetup
{
    private readonly WorkerLocal<string> _token = new();

    [WorkerSetup]
    public async void LogIn()
    {
        await Task.Yield();
        _token.Value = "token";
    }

    [Benchmark]
    public string CallsAfterAnAsyncVoidSetup() => _token.Value;
}
