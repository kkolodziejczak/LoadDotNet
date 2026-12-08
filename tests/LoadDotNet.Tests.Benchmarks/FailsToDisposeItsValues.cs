using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Every call succeeds, but the values the workers kept throw when disposed, which fails the case.</summary>
[LoadTest(Workers = 2, DurationSeconds = 0.3, WarmupSeconds = 0)]
public class FailsToDisposeItsValues
{
    private readonly WorkerLocal<Connection> _connection = new();

    [WorkerSetup]
    public void Connect() => _connection.Value = new Connection();

    [Benchmark]
    public void SucceedsUntilDisposed() => _ = _connection.Value;

    private sealed class Connection : IDisposable
    {
        public void Dispose() => throw new InvalidOperationException("close failed");
    }
}
