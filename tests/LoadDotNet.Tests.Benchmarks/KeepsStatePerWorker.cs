using System.Collections.Concurrent;
using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>
/// Each worker logs in once and keeps its own session through the warmup and the measured phase. A call that sees
/// anything else fails with what it saw; [GlobalCleanup] throws if a session was not disposed before it.
/// </summary>
[LoadTest(Workers = 3, DurationSeconds = 0.5, WarmupSeconds = 0.2)]
public class KeepsStatePerWorker
{
    private readonly WorkerLocal<Session> _session = new();
    private readonly ConcurrentBag<Session> _sessions = [];

    [WorkerSetup]
    public async Task LogIn()
    {
        await Task.Yield();
        var session = new Session();
        _sessions.Add(session);
        _session.Value = session;
    }

    [Benchmark]
    public void UsesItsOwnSession()
    {
        var session = _session.Value;
        if (!session.Enter()) Load.Fail("Two workers used one session at once.");
        if (_sessions.Count != 3) Load.Fail($"{_sessions.Count} sessions for 3 workers.");
        session.Leave();
    }

    [GlobalCleanup]
    public void CheckSessionsWereDisposed()
    {
        if (_sessions.Any(session => !session.IsDisposed)) throw new InvalidOperationException("A session was not disposed before [GlobalCleanup].");
        Console.WriteLine($"// KeepsStatePerWorker: [GlobalCleanup] found all {_sessions.Count} sessions disposed.");
    }

    private sealed class Session : IDisposable
    {
        private int _users;

        public bool IsDisposed { get; private set; }

        public bool Enter() => Interlocked.Increment(ref _users) == 1;

        public void Leave() => Interlocked.Decrement(ref _users);

        public void Dispose() => IsDisposed = true;
    }
}
