using System.Runtime.ExceptionServices;
using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running.Arrivals;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Running;

/// <summary>
/// One measured window of load. The constructor allocates every worker's state, and the window opens only once
/// every worker has started, so the window holds nothing but the calls under load and their recording.
/// </summary>
public sealed class LoadPhase
{
    /// <summary>How long workers between calls get to leave once admission closes.</summary>
    private static readonly TimeSpan LeaveWithin = TimeSpan.FromMilliseconds(100);

    private readonly Workload _workload;
    private readonly LoadProfile _profile;
    private readonly TimeProvider _time;
    private readonly ILoadPhaseObserver _observer;
    private readonly WorkerRecorder[] _recorders;
    private readonly ArrivalModel _arrivals;
    private readonly double _nanosecondsPerTick;
    private int _started;

    /// <summary>Prepares a phase.</summary>
    /// <param name="workload">The call to put under load.</param>
    /// <param name="profile">How many workers call it, how often, and for how long.</param>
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
        _arrivals = ArrivalModel.For(profile, _time);
        var steadyFrom = Clock.Ticks(profile.RampUp, _time);
        _recorders = Enumerable.Range(0, profile.Workers).Select(_ => new WorkerRecorder(seconds, _time.TimestampFrequency, steadyFrom)).ToArray();
    }

    /// <summary>
    /// Starts every worker (and the pacer of an open-model profile), opens the window once all have started, then
    /// waits for the window and up to <see cref="LoadProfile.DrainTimeout"/> of real time for calls still running.
    /// After that no worker starts another call: one still inside a call is abandoned. A phase runs once.
    /// </summary>
    /// <param name="cancellationToken">Stops every worker before its next call.</param>
    public LoadPhaseResult Run(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("A load phase runs once; create a new one.");

        using var gate = new StartGate(_profile.Workers + _arrivals.Pacers);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pacing = _arrivals.Start(gate, over.Token);
        var workers = StartWorkers(gate, over.Token);
        // Stryker disable once Statement : timing rule (no worker starts late into the window); a test would need control over thread start-up.
        gate.WaitForAll();
        _observer.WindowOpening();
        gate.Open(Window.Opening(_time.GetTimestamp(), _profile.Duration, _time.TimestampFrequency));
        if (!WaitFor(workers, _profile.Duration + _profile.DrainTimeout)) CloseAdmission(over, workers);
        _observer.WindowClosed();
        // The pacer ends with the window; it completes its task a moment after it wakes the workers for the last time.
        WaitFor([pacing], _profile.DrainTimeout);
        RethrowFailure([.. workers, pacing]);

        var elapsed = _time.GetElapsedTime(gate.Window.Start);
        var finished = _recorders.Where((_, index) => workers[index].IsCompletedSuccessfully).ToArray();
        return LoadPhaseResult.Merge(finished, _profile.Workers - finished.Length, _arrivals.Offered, _arrivals.Dropped, _profile, elapsed);
    }

    /// <summary>
    /// The drain timeout ran out: no worker may start another call, queued or not. Workers between calls leave within
    /// <see cref="LeaveWithin"/>; those still inside a call are abandoned, and stop when their call returns.
    /// </summary>
    private static void CloseAdmission(CancellationTokenSource over, Task[] workers)
    {
        over.Cancel();
        // Stryker disable once all : gives workers between calls time to leave; how long they take depends on the machine, not the code.
        WaitFor(workers, LeaveWithin);
    }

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

    private Task StartWorker(int index, WorkerRecorder recorder, StartGate gate, CancellationToken cancellationToken)
    {
        var worker = new Worker(recorder, _arrivals.CursorFor(index));
        return _workload.Match(
            sync => DedicatedThread.Start($"LoadDotNet worker {index}", ThreadPriority.Normal, () => CallInTurn(sync.Call, worker, gate, cancellationToken)),
            async => Task.Run(() => CallInTurnAsync(async.Call, worker, gate, cancellationToken), CancellationToken.None));
    }

    private void CallInTurn(Action call, Worker worker, StartGate gate, CancellationToken cancellationToken)
    {
        // Stryker disable once all : runs only when the runtime cannot start a thread; a test would need control over thread start-up.
        if (!gate.Pass()) return;
        var window = gate.Window;
        while (true)
        {
            switch (worker.Cursor.Next(window, cancellationToken))
            {
                case Arrival.Due:
                    var failed = Failed(call);
                    Record(worker, window, failed);
                    break;
                case Arrival.NotYet:
                    // Stryker disable once all : only changes how long a wait spins or sleeps, not what it waits for; tests cannot see CPU use.
                    worker.Cursor.Wait(window, cancellationToken);
                    break;
                default:
                    return;
            }
        }
    }

    private async Task CallInTurnAsync(Func<ValueTask> call, Worker worker, StartGate gate, CancellationToken cancellationToken)
    {
        // Stryker disable once all : runs only when the runtime cannot start a thread; a test would need control over thread start-up.
        if (!await gate.PassAsync()) return;
        var window = gate.Window;
        while (true)
        {
            var next = worker.Cursor.Next(window, cancellationToken);
            if (next == Arrival.NoMore) return;
            if (next == Arrival.NotYet)
            {
                // Stryker disable once all : only changes how long a wait spins or sleeps, not what it waits for; tests cannot see CPU use.
                await worker.Cursor.WaitAsync(window, cancellationToken);
                continue;
            }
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
            Record(worker, window, failed);
        }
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

    /// <summary>Records the call that just returned: its second and its latency both count from when it was due.</summary>
    private void Record(Worker worker, Window window, bool failed)
    {
        var ended = _time.GetTimestamp();
        var due = worker.Cursor.Due;
        worker.Recorder.Record(due - window.Start, (long)((ended - due) * _nanosecondsPerTick), failed);
    }

    /// <summary>
    /// Waits in real time on this thread, not on a thread-pool timer: a pool kept busy by the calls under load must
    /// not be able to delay the timeout. True when every task ended. Failures are left to <see cref="RethrowFailure"/>,
    /// which also sees the ones that ended while another task was still running.
    /// </summary>
    private static bool WaitFor(Task[] tasks, TimeSpan timeout)
    {
        try
        {
            return Task.WaitAll(tasks, timeout);
        }
        catch (AggregateException)
        {
            // Stryker disable once all : either answer leads to the same rethrow; only the order of two waits changes.
            return true; // every task ended, and one failed
        }
    }

    /// <summary>A failure of a worker or the pacer itself (not of a call) is thrown here, never lost.</summary>
    private static void RethrowFailure(Task[] tasks)
    {
        if (tasks.FirstOrDefault(task => task.IsFaulted)?.Exception is { } failure)
            ExceptionDispatchInfo.Throw(failure.InnerExceptions[0]);
    }

    /// <summary>What one worker owns: where its calls come from and what it saw.</summary>
    private sealed record Worker(WorkerRecorder Recorder, ArrivalCursor Cursor);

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
