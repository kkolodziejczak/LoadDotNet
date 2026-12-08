namespace LoadDotNet.Core.Running;

/// <summary>
/// Holds every worker until all of them have started, then lets them go together into the same window. Without it
/// the window would open while late workers (a busy thread pool, many threads) were still starting, and early ones
/// would use up part of it alone.
/// </summary>
internal sealed class StartGate : IDisposable
{
    private readonly CountdownEvent _arrived;
    private readonly TaskCompletionSource<bool> _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Window _window;

    public StartGate(int workers) => _arrived = new CountdownEvent(workers);

    /// <summary>The window the workers call in; read only after the gate opened.</summary>
    public Window Window => _window;

    /// <summary>Sync worker: arrives and blocks until the gate opens. False when the phase was aborted.</summary>
    public bool Pass()
    {
        _arrived.Signal();
        return _opened.Task.GetAwaiter().GetResult();
    }

    /// <summary>Async worker: arrives and waits without holding a thread. False when the phase was aborted.</summary>
    public Task<bool> PassAsync()
    {
        _arrived.Signal();
        return _opened.Task;
    }

    /// <summary>Waits until every worker has arrived.</summary>
    public void WaitForAll() => _arrived.Wait();

    /// <summary>Lets every worker go into <paramref name="window"/>.</summary>
    public void Open(Window window)
    {
        _window = window;
        _opened.SetResult(true);
    }

    /// <summary>Sends every worker that already arrived, or still will, home without a call.</summary>
    // Stryker disable once Boolean : a worker let in instead finds an empty window and makes no call, and the phase throws anyway.
    public void Abort() => _opened.TrySetResult(false);

    public void Dispose() => _arrived.Dispose();
}
