using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>
/// The first call interrupts the thread that runs the case, which ends the phase with an exception while that call
/// still uses its session: the session must not be disposed under it.
/// </summary>
[LoadTest(Workers = 1, DurationSeconds = 0.3, WarmupSeconds = 0)]
public class InterruptsTheEngine
{
    private readonly WorkerLocal<Session> _session = new();
    private Thread? _engine;
    private int _interrupted;

    /// <summary>[GlobalSetup] runs on the thread that then runs the case.</summary>
    [GlobalSetup]
    public void FindTheEngine() => _engine = Thread.CurrentThread;

    [WorkerSetup]
    public void LogIn() => _session.Value = new Session();

    [Benchmark]
    public void InterruptsWhileInACall()
    {
        var session = _session.Value;
        if (Interlocked.Exchange(ref _interrupted, 1) == 1) return;
        _engine!.Interrupt();
        Thread.Sleep(TimeSpan.FromSeconds(1));
        session.Use();
    }

    private sealed class Session : IDisposable
    {
        private bool _disposed;

        public void Use()
        {
            if (_disposed) Console.WriteLine("// InterruptsTheEngine: a session was used after it was disposed.");
        }

        public void Dispose()
        {
            _disposed = true;
            Console.WriteLine("// InterruptsTheEngine: a session was disposed.");
        }
    }
}
