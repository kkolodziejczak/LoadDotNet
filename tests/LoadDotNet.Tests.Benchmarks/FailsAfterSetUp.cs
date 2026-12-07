using System.Collections.Concurrent;
using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>Workers log in, then every call fails, so the case fails; the sessions are still disposed.</summary>
[LoadTest(Workers = 2, DurationSeconds = 0.3, WarmupSeconds = 0)]
public class FailsAfterSetUp
{
    private readonly WorkerLocal<Session> _session = new();
    private readonly ConcurrentBag<Session> _sessions = [];

    [WorkerSetup]
    public void LogIn()
    {
        var session = new Session();
        _sessions.Add(session);
        _session.Value = session;
    }

    [Benchmark]
    public void RefusedAfterLogIn() => throw new InvalidOperationException($"Refused after login {_session.Value.GetType().Name}.");

    [GlobalCleanup]
    public void CheckSessionsWereDisposed()
    {
        var disposed = _sessions.Count(session => session.IsDisposed);
        Console.WriteLine($"// FailsAfterSetUp: [GlobalCleanup] found {disposed} of {_sessions.Count} sessions disposed.");
    }

    private sealed class Session : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
