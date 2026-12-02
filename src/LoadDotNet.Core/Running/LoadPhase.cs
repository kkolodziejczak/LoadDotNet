using System.Runtime.ExceptionServices;
using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Running;

/// <summary>
/// One measured window of load. The constructor allocates every worker's state, and the window opens only once
/// every worker has started, so the window holds nothing but the calls under load and their recording.
/// </summary>
public sealed class LoadPhase
{
    private readonly Workload _workload;
    private readonly LoadProfile _profile;
    private readonly TimeProvider _time;
    private readonly ILoadPhaseObserver _observer;
    private readonly WorkerRecorder[] _recorders;
    private readonly double _nanosecondsPerTick;
    private int _started;

    /// <summary>Prepares a phase.</summary>
    /// <param name="workload">The call to put under load.</param>
    /// <param name="profile">How many workers call it, and for how long.</param>
    /// <param name="time">Source of the timestamps calls are measured with; <see cref="TimeProvider.System"/> when omitted.</param>
    /// <param name="observer">Told when the window opens and closes; nobody when omitted.</param>
    public LoadPhase(Workload workload, LoadProfile profile, TimeProvider? time = null, ILoadPhaseObserver? observer = null)
    {
        ArgumentNullException.ThrowIfNull(workload);
        ArgumentNullException.ThrowIfNull(profile);
        _workload = workload;
        _profile = profile;
        _time = time ?? TimeProvider.System;
        _observer = observer ?? NoObserver.Instance;
        _nanosecondsPerTick = 1e9 / _time.TimestampFrequency;
        var seconds = (int)Math.Ceiling(profile.Duration.TotalSeconds);
        var steadyFrom = Ticks(profile.RampUp);
        _recorders = Enumerable.Range(0, profile.Workers).Select(_ => new WorkerRecorder(seconds, _time.TimestampFrequency, steadyFrom)).ToArray();
    }

    /// <summary>
    /// Starts every worker, opens the window once all have started, then waits for the window and up to
    /// <see cref="LoadProfile.DrainTimeout"/> of real time for calls still running. A phase runs once.
    /// </summary>
    /// <param name="cancellationToken">Stops every worker before its next call.</param>
    public LoadPhaseResult Run(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("A load phase runs once; create a new one.");

        using var gate = new StartGate(_profile.Workers);
        var workers = StartWorkers(gate, cancellationToken);
        // Stryker disable once Statement : timing rule (no worker starts late into the window); a test would need control over thread start-up.
        gate.WaitForAll();
        _observer.WindowOpening();
        gate.Open(Window.Opening(_time.GetTimestamp(), _profile.Duration, _time.TimestampFrequency));
        WaitForWorkers(workers, _profile.Duration + _profile.DrainTimeout);
        _observer.WindowClosed();

        var elapsed = _time.GetElapsedTime(gate.Window.Start);
        var finished = _recorders.Where((_, index) => workers[index].IsCompletedSuccessfully).ToArray();
        return LoadPhaseResult.Merge(finished, _profile.Workers - finished.Length, _profile, elapsed);
    }

    private long Ticks(TimeSpan span) => (long)(span.TotalSeconds * _time.TimestampFrequency);

    /// <summary>Starts one worker per recorder. If one fails to start, those already started are sent home.</summary>
    private Task[] StartWorkers(StartGate gate, CancellationToken cancellationToken)
    {
        var workers = new List<Task>(_recorders.Length);
        try
        {
            foreach (var recorder in _recorders) workers.Add(StartWorker(workers.Count, recorder, gate, cancellationToken));
            return [.. workers];
        }
        // Stryker disable Statement,Block : runs only when the runtime cannot start a thread; a test would need control over thread start-up.
        catch
        {
            gate.Abort();
            Task.WaitAll([.. workers], CancellationToken.None);
            throw;
        }
        // Stryker restore Statement,Block
    }

    /// <summary>Starts worker <paramref name="index"/>; its first call waits for its turn in the ramp-up.</summary>
    private Task StartWorker(int index, WorkerRecorder recorder, StartGate gate, CancellationToken cancellationToken)
    {
        var turn = Ticks(_profile.RampUp * index / _profile.Workers);
        return _workload.Match(
            sync => StartDedicatedThread(index, () => CallBackToBack(sync.Call, recorder, gate, turn, cancellationToken)),
            async => Task.Run(() => CallBackToBackAsync(async.Call, recorder, gate, turn, cancellationToken), CancellationToken.None));
    }

    private static Task StartDedicatedThread(int index, Action body)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => RunToCompletion(body, completion)) { IsBackground = true, Name = $"LoadDotNet worker {index}" };
        thread.Start();
        return completion.Task;
    }

    private static void RunToCompletion(Action body, TaskCompletionSource completion)
    {
        try
        {
            body();
            completion.SetResult();
        }
        catch (Exception exception)
        {
            completion.SetException(exception);
        }
    }

    private void CallBackToBack(Action call, WorkerRecorder recorder, StartGate gate, long turn, CancellationToken cancellationToken)
    {
        if (!gate.Pass()) return;
        var window = gate.Window;
        WaitUntil(window.Start + turn, cancellationToken).GetAwaiter().GetResult();
        while (!cancellationToken.IsCancellationRequested)
        {
            var started = _time.GetTimestamp();
            if (started >= window.End) return;
            var failed = Failed(call);
            Record(recorder, window, started, failed);
        }
    }

    private async Task CallBackToBackAsync(Func<ValueTask> call, WorkerRecorder recorder, StartGate gate, long turn, CancellationToken cancellationToken)
    {
        if (!await gate.PassAsync()) return;
        var window = gate.Window;
        await WaitUntil(window.Start + turn, cancellationToken);
        while (!cancellationToken.IsCancellationRequested)
        {
            var started = _time.GetTimestamp();
            if (started >= window.End) return;
            var failed = false;
            try
            {
                // Awaited here rather than in a helper: one state machine per worker, no allocation per call.
                // Workers run on the thread pool, which has no synchronization context to return to.
                await call();
            }
            catch (Exception)
            {
                failed = true;
            }
            Record(recorder, window, started, failed);
        }
    }

    /// <summary>
    /// Waits on the clock's own timer until its time comes; returns at once when it has. Cancellation ends the wait
    /// early without an exception: the worker's loop then sees the token and stops.
    /// </summary>
    private async Task WaitUntil(long timestamp, CancellationToken cancellationToken)
    {
        var remaining = timestamp - _time.GetTimestamp();
        if (remaining <= 0) return;
        await Task.Delay(TimeSpan.FromSeconds((double)remaining / _time.TimestampFrequency), _time, cancellationToken)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private static bool Failed(Action call)
    {
        try
        {
            call();
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private void Record(WorkerRecorder recorder, Window window, long started, bool failed)
    {
        var ended = _time.GetTimestamp();
        recorder.Record(started - window.Start, (long)((ended - started) * _nanosecondsPerTick), failed);
    }

    /// <summary>
    /// Waits in real time on this thread, not on a thread-pool timer: a pool kept busy by the calls under load must
    /// not be able to delay the timeout. Workers still inside a call afterwards are abandoned. A failure of a
    /// worker itself (not of a call) is rethrown here.
    /// </summary>
    private static void WaitForWorkers(Task[] workers, TimeSpan timeout)
    {
        try
        {
            Task.WaitAll(workers, timeout);
        }
        catch (AggregateException failure)
        {
            ExceptionDispatchInfo.Throw(failure.InnerExceptions[0]);
        }
    }

    private sealed class NoObserver : ILoadPhaseObserver
    {
        public static readonly NoObserver Instance = new();

        public void WindowOpening()
        {
        }

        public void WindowClosed()
        {
        }
    }
}
