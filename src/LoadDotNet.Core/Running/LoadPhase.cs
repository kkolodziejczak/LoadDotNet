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

    /// <summary>How long the pacer may take to finish once the workers are done.</summary>
    private static readonly TimeSpan PacerEndsWithin = TimeSpan.FromSeconds(1);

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
        var workers = StartWorkers(gate, pacing, over.Token);
        // Stryker disable once Statement : timing rule (no worker starts late into the window); a test would need control over thread start-up.
        gate.WaitForAll();
        _observer.WindowOpening();
        gate.Open(Window.Opening(_time.GetTimestamp(), _profile.Duration, _time));
        var abandoned = WaitFor([.. workers.Select(worker => worker.Task)], _profile.Duration + _profile.DrainTimeout) ? [] : CloseAdmission(over, workers);
        _observer.WindowClosed();
        // The pacer ends with the window, at most one short sleep later, so this wait does not depend on the drain timeout.
        WaitFor([pacing], PacerEndsWithin);
        RethrowFailure([.. workers.Select(worker => worker.Task), pacing]);

        var elapsed = _time.GetElapsedTime(gate.Window.Start);
        var finished = workers.Where(worker => !abandoned.Contains(worker)).Select(worker => worker.Recorder).ToArray();
        // Dropped before offered: the pacer counts an offer before its drop, so this order never sees a drop without its offer.
        var dropped = _arrivals.Dropped;
        return LoadPhaseResult.Merge(finished, abandoned.Count, _arrivals.Offered, dropped, _profile, elapsed);
    }

    /// <summary>
    /// The drain timeout ran out: from now on no worker starts a call, queued or not. The workers inside a call at this
    /// moment are abandoned, however soon their call returns: the cut-off is the drain timeout. The others are between
    /// calls and leave within <see cref="LeaveWithin"/>; one that does not is abandoned too.
    /// </summary>
    private static HashSet<Worker> CloseAdmission(CancellationTokenSource over, Worker[] workers)
    {
        over.Cancel();
        // Stryker disable once Statement : a fence against a reordering no test can schedule.
        Interlocked.MemoryBarrier(); // pairs with the barrier in Worker.TryEnter: either it sees the cancellation, or we see it in its call
        var abandoned = workers.Where(worker => worker.InCall).ToHashSet();
        var leaving = workers.Where(worker => !abandoned.Contains(worker)).ToArray();
        // Stryker disable once Statement : how fast a worker between calls leaves depends on the machine, not the code.
        WaitFor([.. leaving.Select(worker => worker.Task)], LeaveWithin);
        abandoned.UnionWith(leaving.Where(worker => !worker.Task.IsCompleted));
        return abandoned;
    }

    /// <summary>Starts one worker per recorder. If one fails to start, those already started are sent home.</summary>
    private Worker[] StartWorkers(StartGate gate, Task pacing, CancellationToken cancellationToken)
    {
        var workers = new List<Worker>(_recorders.Length);
        try
        {
            foreach (var recorder in _recorders) workers.Add(StartWorker(workers.Count, recorder, gate, cancellationToken));
            return [.. workers];
        }
        // Stryker disable Statement,Block : runs only when the runtime cannot start a thread; a test would need control over thread start-up.
        catch
        {
            gate.Abort();
            Task.WaitAll([.. workers.Select(worker => worker.Task), pacing], CancellationToken.None);
            throw;
        }
        // Stryker restore Statement,Block
    }

    private Worker StartWorker(int index, WorkerRecorder recorder, StartGate gate, CancellationToken cancellationToken)
    {
        var worker = new Worker(recorder, _arrivals.CursorFor(index));
        worker.Task = _workload.Match(
            sync => DedicatedThread.Start($"LoadDotNet worker {index}", ThreadPriority.Normal, () => CallInTurn(sync.Call, worker, gate, cancellationToken)),
            async => Task.Run(() => CallInTurnAsync(async.Call, worker, gate, cancellationToken), CancellationToken.None));
        return worker;
    }

    private void CallInTurn(Action call, Worker worker, StartGate gate, CancellationToken cancellationToken)
    {
        // Stryker disable once Statement : runs only when the runtime cannot start a thread; a test would need control over thread start-up.
        if (!gate.Pass()) return;
        var window = gate.Window;
        while (Step(call, worker, window, cancellationToken))
        {
        }
    }

    /// <summary>One step of a sync worker: a due call, or a wait for the next one. False when the worker is done.</summary>
    private bool Step(Action call, Worker worker, Window window, CancellationToken cancellationToken)
    {
        switch (worker.Cursor.Next(window, cancellationToken))
        {
            case Arrival.Due:
                return MakeCall(call, worker, window, cancellationToken);
            case Arrival.NotYet:
                // Stryker disable once all : only changes how long a wait spins or sleeps, not what it waits for; tests cannot see CPU use.
                worker.Cursor.Wait(window, cancellationToken);
                return true;
            default:
                return false;
        }
    }

    private async Task CallInTurnAsync(Func<ValueTask> call, Worker worker, StartGate gate, CancellationToken cancellationToken)
    {
        // Stryker disable once Statement : runs only when the runtime cannot start a thread; a test would need control over thread start-up.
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
            if (!worker.TryEnter(cancellationToken)) return;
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
            worker.Leave();
            Record(worker, window, failed);
        }
    }

    /// <summary>Makes one due call and records it; false when admission had closed, so no call was made.</summary>
    private bool MakeCall(Action call, Worker worker, Window window, CancellationToken cancellationToken)
    {
        // Stryker disable once Boolean : a refused worker that asks again is told there are no more calls.
        if (!worker.TryEnter(cancellationToken)) return false;
        var failed = Failed(call);
        worker.Leave();
        Record(worker, window, failed);
        return true;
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
            // Stryker disable once Boolean : either way every task has ended and the failure is rethrown.
            return true; // every task ended, and one failed or was canceled
        }
    }

    /// <summary>
    /// A failure of a worker or the pacer itself (not of a call) is thrown here, never lost: a fault, or a cancellation
    /// that escaped the worker's own code. Awaiting the task throws the original exception.
    /// </summary>
    private static void RethrowFailure(Task[] tasks) =>
        tasks.FirstOrDefault(task => task.IsFaulted || task.IsCanceled)?.GetAwaiter().GetResult();

    /// <summary>
    /// What one worker owns: where its calls come from, what it saw, and whether it is inside a call right now, which
    /// decides whether it is abandoned when the drain timeout runs out.
    /// </summary>
    private sealed class Worker(WorkerRecorder recorder, ArrivalCursor cursor)
    {
        private int _inCall;

        public WorkerRecorder Recorder => recorder;

        public ArrivalCursor Cursor => cursor;

        public Task Task { get; set; } = Task.CompletedTask;

        public bool InCall => Volatile.Read(ref _inCall) == 1;

        /// <summary>
        /// Marks the worker inside a call, unless admission has closed; then it starts nothing more. The full barrier
        /// pairs with the one in <see cref="CloseAdmission"/>: the closer either sees this worker in its call, or this
        /// worker sees the cancellation.
        /// </summary>
        public bool TryEnter(CancellationToken cancellationToken)
        {
            Interlocked.Exchange(ref _inCall, 1);
            if (!cancellationToken.IsCancellationRequested) return true;
            // Stryker disable once Statement : seen only by a closer that looks between the cancellation and this line, which no test can schedule.
            Volatile.Write(ref _inCall, 0);
            return false;
        }

        public void Leave() => Volatile.Write(ref _inCall, 0);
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
