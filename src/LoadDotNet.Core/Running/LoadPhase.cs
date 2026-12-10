using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running.Arrivals;
using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Running;

/// <summary>
/// One measured window of load. The constructor allocates every worker's state, and the window opens only once
/// every worker has started, so the window holds nothing but the calls under load and their recording.
/// </summary>
public sealed class LoadPhase
{
    /// <summary>How long the pacer may take to finish once the workers are done.</summary>
    private static readonly TimeSpan PacerEndsWithin = TimeSpan.FromSeconds(10);

    private readonly Func<Worker, StartGate, CancellationToken, Task> _start;
    private readonly string[]? _userNames;
    private readonly LoadProfile _profile;
    private readonly TimeProvider _time;
    private readonly ILoadPhaseObserver _observer;
    private readonly WorkerStates _workers;
    private readonly WorkerRecorder[] _recorders;
    private readonly ArrivalModel _arrivals;
    private readonly double _nanosecondsPerTick;
    private int _started;

    /// <summary>Prepares a phase.</summary>
    /// <param name="workload">The call to put under load.</param>
    /// <param name="profile">How many workers call it, how often, and for how long.</param>
    /// <param name="time">Source of the timestamps calls are measured with; <see cref="TimeProvider.System"/> when omitted.</param>
    /// <param name="observer">Told when the window opens and closes; nobody when omitted.</param>
    /// <param name="workers">
    /// The state of each worker, kept from an earlier phase and set up through <see cref="WorkerStates.SetUp"/>; as many as
    /// <see cref="LoadProfile.Workers"/>. New states, none of them set up, when omitted.
    /// </param>
    public LoadPhase(Workload workload, LoadProfile profile, TimeProvider? time = null, ILoadPhaseObserver? observer = null, WorkerStates? workers = null)
        : this(Starter(workload), null, profile, time, observer, workers)
    {
    }

    /// <summary>Prepares a phase of a mix: each call of a worker is a visit of one of its user types.</summary>
    /// <param name="mix">The user types to put under load.</param>
    /// <param name="profile">How many workers make visits, how often, and for how long.</param>
    /// <param name="time">Source of the timestamps visits and steps are measured with; <see cref="TimeProvider.System"/> when omitted.</param>
    /// <param name="observer">Told when the window opens and closes; nobody when omitted.</param>
    /// <param name="workers">
    /// The state of each worker, kept from an earlier phase and set up through <see cref="WorkerStates.SetUp"/>; as many as
    /// <see cref="LoadProfile.Workers"/>. New states, none of them set up, when omitted.
    /// </param>
    public static LoadPhase Of(Mix mix, LoadProfile profile, TimeProvider? time = null, ILoadPhaseObserver? observer = null, WorkerStates? workers = null)
    {
        ArgumentNullException.ThrowIfNull(mix);
        var visits = Visits.Of(mix);
        return new LoadPhase(Starter(visits), visits.UserNames, profile, time, observer, workers);
    }

    private LoadPhase(Func<LoadPhase, Func<Worker, StartGate, CancellationToken, Task>> start, string[]? userNames, LoadProfile profile,
        TimeProvider? time, ILoadPhaseObserver? observer, WorkerStates? workers)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _start = start(this);
        _userNames = userNames;
        _profile = profile;
        _time = time ?? TimeProvider.System;
        _observer = observer ?? NoObserver.Instance;
        _workers = workers ?? new WorkerStates(profile.Workers);
        if (_workers.Count != profile.Workers)
            throw new ArgumentException($"The phase has {profile.Workers} workers but {_workers.Count} worker states.", nameof(workers));
        _nanosecondsPerTick = 1e9 / _time.TimestampFrequency;
        var seconds = (int)Math.Ceiling(profile.Duration.TotalSeconds);
        _arrivals = ArrivalModel.For(profile, _time);
        var steadyFrom = Clock.Ticks(profile.RampUp, _time);
        _recorders = Enumerable.Range(0, profile.Workers).Select(_ => new WorkerRecorder(seconds, _time.TimestampFrequency, steadyFrom)).ToArray();
    }

    /// <summary>
    /// Starts every worker (and the pacer of an open-model profile), opens the window once all have started, then
    /// waits for the window and up to <see cref="LoadProfile.DrainTimeout"/> of real time for calls still running.
    /// After that no worker admits another call; one that had admitted a call is abandoned, and its call may still be
    /// running, or even about to start, when this returns. An abandoned worker keeps its state, and its place in the
    /// <see cref="WorkerStates"/> gets a new one. A phase runs once.
    /// </summary>
    /// <param name="cancellationToken">Stops every worker before its next call.</param>
    public LoadPhaseResult Run(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("A load phase runs once; create a new one.");

        using var gate = new StartGate(_profile.Workers + _arrivals.Pacers);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pacing = _arrivals.Start(gate, over.Token, cancellationToken);
        var workers = StartWorkers(gate, pacing, over.Token);
        OpenWindow(gate, workers, pacing);
        var abandoned = EndWindow(workers, over);
        Abandon(abandoned);
        _observer.WindowClosed();
        // Cancelled only after the workers were closed: cancellation runs callbacks, which must not move the cut-off. It
        // wakes workers that wait, and stops a pacer whose workers all broke before the window ended.
        over.Cancel();
        // The pacer ends with the window, at most one short sleep later; its counts are final only then.
        var pacerEnded = WaitFor([pacing], PacerEndsWithin);
        RethrowFailure([.. workers.Select(worker => worker.Task), pacing]);
        // Stryker disable once Statement,String : a pacer that does not stop would take a test the full 10 s.
        if (!pacerEnded) throw new TimeoutException("The pacer did not stop after the window ended.");

        var elapsed = _time.GetElapsedTime(gate.Window.Start);
        var finished = workers.Except(abandoned).Select(worker => worker.Recorder).ToArray();
        return LoadPhaseResult.Merge(finished, _userNames, abandoned.Length, _arrivals.Offered, Dropped(workers), _profile, elapsed);
    }

    /// <summary>
    /// What was offered and never admitted as a call: the queue was full, the pacer was late, or the phase was over
    /// first. Null for a model that offers nothing.
    /// </summary>
    private long? Dropped(Worker[] workers) => _arrivals.Offered - workers.Sum(worker => worker.Admitted);

    /// <summary>
    /// The drain timeout ran out: closes every worker, so none admits another call. The workers that had admitted a
    /// call at that moment are abandoned, however soon it returns. The others recorded their last call before they were
    /// closed and record nothing more, so their results can be read at once.
    /// </summary>
    private static Worker[] CloseAdmission(Worker[] workers) => workers.Where(worker => worker.Close()).ToArray();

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
            SendHome(gate, workers, pacing);
            throw;
        }
        // Stryker restore Statement,Block
    }

    /// <summary>
    /// Waits for every worker to start, tells the observer, then opens the window. If any of it fails, as an observer
    /// that throws or a wait that is interrupted, every worker is sent home first, so none is left waiting at the gate.
    /// </summary>
    private void OpenWindow(StartGate gate, Worker[] workers, Task pacing)
    {
        try
        {
            // Stryker disable once Statement : timing rule (no worker starts late into the window); a test would need control over thread start-up.
            gate.WaitForAll();
            _observer.WindowOpening();
            gate.Open(Window.Opening(_time.GetTimestamp(), _profile.Duration, _time));
        }
        catch
        {
            // Stryker disable once Statement : a worker left at the gate makes no call either; sending it home frees its thread, which no test can see.
            SendHome(gate, workers, pacing);
            throw;
        }
    }

    /// <summary>
    /// Waits for the window and up to the drain timeout, then closes admission; returns the workers that were still in a
    /// call. If the wait itself fails, as when this thread is interrupted, it closes admission all the same, abandons
    /// the workers in a call and stops the phase before the failure leaves, so no worker starts another call.
    /// </summary>
    private Worker[] EndWindow(Worker[] workers, CancellationTokenSource over)
    {
        try
        {
            return WaitFor([.. workers.Select(worker => worker.Task)], _profile.Duration + _profile.DrainTimeout) ? [] : CloseAdmission(workers);
        }
        catch
        {
            Abandon(CloseAdmission(workers));
            // Stryker disable once Statement : closed workers make no call either way; this only stops the pacer and waiting workers sooner.
            over.Cancel();
            throw;
        }
    }

    /// <summary>Gives each worker abandoned in a call a new state in its place; the call keeps the old one.</summary>
    private void Abandon(Worker[] abandoned)
    {
        foreach (var worker in abandoned) _workers.Replace(worker.State.Index);
    }

    /// <summary>Sends every worker home without a call and waits until all of them, and the pacer, have gone.</summary>
    private static void SendHome(StartGate gate, IEnumerable<Worker> workers, Task pacing)
    {
        gate.Abort();
        // Stryker disable once Statement : sent home, no worker makes a call; the wait only keeps their threads from outliving the phase.
        Task.WaitAll([.. workers.Select(worker => worker.Task), pacing], CancellationToken.None);
    }

    private Worker StartWorker(int index, WorkerRecorder recorder, StartGate gate, CancellationToken cancellationToken)
    {
        var worker = new Worker(recorder, _arrivals.CursorFor(index), _workers[index]);
        worker.Task = _start(worker, gate, cancellationToken);
        return worker;
    }

    /// <summary>How a phase starts a worker: sync calls on a dedicated thread, async calls and visits on the thread pool.</summary>
    private static Func<LoadPhase, Func<Worker, StartGate, CancellationToken, Task>> Starter(Workload workload)
    {
        ArgumentNullException.ThrowIfNull(workload);
        return workload.Match(
            sync => (Func<LoadPhase, Func<Worker, StartGate, CancellationToken, Task>>)(phase => (worker, gate, cancellationToken) =>
                DedicatedThread.Start($"LoadDotNet worker {worker.State.Index}", ThreadPriority.Normal, () => phase.CallInTurn(sync.Call, worker, gate, cancellationToken))),
            async => Starter(Visits.Of(async.Call)));
    }

    private static Func<LoadPhase, Func<Worker, StartGate, CancellationToken, Task>> Starter(Visits visits) =>
        phase => (worker, gate, cancellationToken) => Task.Run(() => phase.CallInTurnAsync(visits, worker, gate, cancellationToken), CancellationToken.None);

    private void CallInTurn(Action call, Worker worker, StartGate gate, CancellationToken cancellationToken)
    {
        worker.State.MakeCurrent(_time);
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
                return MakeCall(call, worker, window);
            case Arrival.NotYet:
                // Stryker disable once all : only changes how long a wait spins or sleeps, not what it waits for; tests cannot see CPU use.
                worker.Cursor.Wait(window, cancellationToken);
                return true;
            default:
                return false;
        }
    }

    private async Task CallInTurnAsync(Visits visits, Worker worker, StartGate gate, CancellationToken cancellationToken)
    {
        worker.State.MakeCurrent(_time);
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
            if (!worker.TryEnter()) return;
            var user = visits.Pick(worker.State);
            Exception? thrown = null;
            try
            {
                // Awaited here rather than in a helper: one state machine per worker, no allocation per call.
                // Workers run on the thread pool, which has no synchronization context to return to.
                await visits.CallOf(user)();
            }
            catch (Exception exception)
            {
                thrown = exception;
            }
            Record(worker, window, thrown, user);
            worker.Leave();
        }
    }

    /// <summary>Makes one due call and records it; false when admission had closed, so no call was made.</summary>
    private bool MakeCall(Action call, Worker worker, Window window)
    {
        // Stryker disable once Boolean : a closed worker that asks again is refused again, or told there are no more calls.
        if (!worker.TryEnter()) return false;
        Record(worker, window, Thrown(call), user: 0);
        worker.Leave();
        return true;
    }

    /// <summary>Makes the call; what it threw, or null when it threw nothing.</summary>
    private static Exception? Thrown(Action call)
    {
        try
        {
            call();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>
    /// Records the call that just returned: its second and its latency both count from when it was due. It failed when it
    /// gave a reason through its worker's state, which counts first, or threw. A visit of a mix also counts for its user
    /// type, and the steps a call took count for themselves.
    /// </summary>
    private void Record(Worker worker, Window window, Exception? thrown, int user)
    {
        var ended = _time.GetTimestamp();
        var due = worker.Cursor.Due;
        var failure = worker.State.FailureOf(thrown);
        var latency = (long)((ended - due) * _nanosecondsPerTick);
        worker.Recorder.Record(due - window.Start, latency, failure);
        if (_userNames is not null) worker.Recorder.RecordVisit(user, failure is null ? latency : null);
        if (worker.State.TakeSteps() is { Length: > 0 } steps) worker.Recorder.RecordSteps(user, steps);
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
            // A timed wait counts whole milliseconds on a coarse clock and can end early; a window must not be closed
            // before its end, so wait again for whatever is left.
            var started = TimeProvider.System.GetTimestamp();
            // Stryker disable once Equality : with nothing left, one more wait of no time changes nothing.
            for (var left = timeout; left > TimeSpan.Zero; left = timeout - TimeProvider.System.GetElapsedTime(started))
            {
                if (Task.WaitAll(tasks, TimeSpan.FromMilliseconds(Math.Ceiling(left.TotalMilliseconds)))) return true;
            }
            return Task.WaitAll(tasks, TimeSpan.Zero);
        }
        // Stryker disable once Block : either way every task has ended and the failure is rethrown.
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
    /// What one worker owns: where its calls come from, what it saw, its state, and how many calls it has admitted. That count and
    /// whether it is in a call change together, by atomic exchange, so closing the worker and its next or current call
    /// have one order: either the call was admitted first, and the worker is abandoned, or it was closed first, and the
    /// call is refused.
    /// </summary>
    private sealed class Worker(WorkerRecorder recorder, ArrivalCursor cursor, WorkerState state)
    {
        private const long BetweenCalls = 0;
        private const long InCall = 1;
        private const long Closed = 2;
        private const long OneCall = 4;

        // Calls admitted, times OneCall, plus one of the states above. Written by the worker, and once by the closer.
        private long _state = BetweenCalls;

        public WorkerRecorder Recorder => recorder;

        public ArrivalCursor Cursor => cursor;

        public WorkerState State => state;

        public Task Task { get; set; } = Task.CompletedTask;

        /// <summary>Calls admitted, the one it may be in included.</summary>
        public long Admitted => Interlocked.Read(ref _state) / OneCall;

        /// <summary>Admits a call; false when the worker was closed.</summary>
        public bool TryEnter()
        {
            var state = Interlocked.Read(ref _state);
            return state % OneCall == BetweenCalls && Interlocked.CompareExchange(ref _state, state + OneCall + InCall, state) == state;
        }

        /// <summary>The call returned and was recorded; a worker closed meanwhile stays closed.</summary>
        public void Leave()
        {
            var state = Interlocked.Read(ref _state);
            if (state % OneCall == InCall) Interlocked.CompareExchange(ref _state, state - InCall, state);
        }

        /// <summary>Admits no more calls; true when one was admitted and has not been recorded, so the worker is abandoned.</summary>
        public bool Close()
        {
            while (true)
            {
                var state = Interlocked.Read(ref _state);
                var closed = state - (state % OneCall) + Closed;
                if (Interlocked.CompareExchange(ref _state, closed, state) == state) return state % OneCall == InCall;
            }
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
