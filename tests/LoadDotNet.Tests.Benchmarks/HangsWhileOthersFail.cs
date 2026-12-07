using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>
/// One worker never comes back from its first call while every other call fails, so the case fails for the stuck
/// worker. The reason has a pipe, which a table cell must not take for a column border.
/// </summary>
[LoadTest(Workers = 2, DurationSeconds = 0.5, WarmupSeconds = 0, DrainTimeoutSeconds = 0.2)]
public class HangsWhileOthersFail
{
    private readonly WorkerLocal<Session> _session = new();
    private int _hung;

    [WorkerSetup]
    public void LogIn() => _session.Value = new Session();

    [Benchmark]
    public void FailsBesideAStuckWorker()
    {
        var session = _session.Value;
        if (Interlocked.Exchange(ref _hung, 1) == 0) Thread.Sleep(Timeout.Infinite);
        session.Use();
        throw new InvalidOperationException("Busy | retry.");
    }

    private sealed class Session : IDisposable
    {
        private bool _disposed;

        public void Use() => ObjectDisposedException.ThrowIf(_disposed, this);

        public void Dispose()
        {
            _disposed = true;
            Console.WriteLine("// HangsWhileOthersFail: a session was disposed.");
        }
    }
}
