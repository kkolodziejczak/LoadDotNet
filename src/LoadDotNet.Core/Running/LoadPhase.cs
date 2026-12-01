using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Running;

/// <summary>
/// One measured window of load. The constructor allocates every worker's state, so a memory snapshot taken
/// between construction and <see cref="Run"/> sees only the code under load and the recording loop.
/// </summary>
public sealed class LoadPhase
{
    private readonly Workload _workload;
    private readonly LoadProfile _profile;
    private readonly TimeProvider _time;
    private readonly WorkerRecorder[] _recorders;
    private readonly double _nanosecondsPerTick;
    private int _started;

    /// <summary>Prepares a phase.</summary>
    /// <param name="workload">The call to put under load.</param>
    /// <param name="profile">How many workers call it, and for how long.</param>
    /// <param name="time">Source of timestamps and timers; <see cref="TimeProvider.System"/> when omitted.</param>
    public LoadPhase(Workload workload, LoadProfile profile, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(workload);
        ArgumentNullException.ThrowIfNull(profile);
        _workload = workload;
        _profile = profile;
        _time = time ?? TimeProvider.System;
        _nanosecondsPerTick = 1e9 / _time.TimestampFrequency;
        var seconds = (int)Math.Ceiling(profile.Duration.TotalSeconds);
        _recorders = Enumerable.Range(0, profile.Workers).Select(_ => new WorkerRecorder(seconds, _time.TimestampFrequency)).ToArray();
    }

    /// <summary>
    /// Runs the phase and waits for it: the window, then up to <see cref="LoadProfile.DrainTimeout"/> for calls
    /// still running. A phase runs once.
    /// </summary>
    /// <param name="cancellationToken">Stops every worker before its next call.</param>
    public LoadPhaseResult Run(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("A load phase runs once; create a new one.");

        var window = new Window(_time.GetTimestamp(), _profile.Duration, _time.TimestampFrequency);
        var workers = _recorders.Select((recorder, index) => StartWorker(index, recorder, window, cancellationToken)).ToArray();
        WaitForWorkers(Task.WhenAll(workers), _profile.Duration + _profile.DrainTimeout);
        var elapsed = _time.GetElapsedTime(window.Start);

        var finished = _recorders.Where((_, index) => workers[index].IsCompletedSuccessfully).ToArray();
        return LoadPhaseResult.Merge(finished, _profile.Workers - finished.Length, _profile.Duration, elapsed);
    }

    private Task StartWorker(int index, WorkerRecorder recorder, Window window, CancellationToken cancellationToken) => _workload.Match(
        sync => StartDedicatedThread(index, () => CallBackToBack(sync.Call, recorder, window, cancellationToken)),
        async => Task.Run(() => CallBackToBackAsync(async.Call, recorder, window, cancellationToken), CancellationToken.None));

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

    private void CallBackToBack(Action call, WorkerRecorder recorder, Window window, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var started = _time.GetTimestamp();
            if (started >= window.End) return;
            var failed = Failed(call);
            Record(recorder, window, started, failed);
        }
    }

    private async Task CallBackToBackAsync(Func<ValueTask> call, WorkerRecorder recorder, Window window, CancellationToken cancellationToken)
    {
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

    private void WaitForWorkers(Task all, TimeSpan timeout)
    {
        try
        {
            all.WaitAsync(timeout, _time).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            // Workers still inside a call are abandoned; the result leaves them out.
        }
    }

    private readonly record struct Window(long Start, long End)
    {
        public Window(long start, TimeSpan duration, long ticksPerSecond)
            : this(start, start + (long)(duration.TotalSeconds * ticksPerSecond))
        {
        }
    }
}
