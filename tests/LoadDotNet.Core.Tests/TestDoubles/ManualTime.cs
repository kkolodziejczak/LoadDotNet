namespace LoadDotNet.Core.Tests.TestDoubles;

/// <summary>
/// A clock that only moves when a test moves it, typically from inside the workload ("this call takes 100 µs").
/// Ticks are nanoseconds unless the test picks another rate. Like a real clock it does not start at zero. Its timers
/// (Task.Delay with this provider) fire when the clock passes their due time; drain timeouts are not timers and stay
/// real, so they still end.
/// </summary>
internal sealed class ManualTime(long ticksPerSecond = 1_000_000_000) : TimeProvider
{
    private readonly Lock _timersLock = new();
    private readonly List<ManualTimer> _timers = [];
    private const long Origin = 1_000_000_000_000;
    private long _now = Origin;
    private long _reads;
    private long _failingRead = -1;
    private TimeSpan _perRead;
    private Func<Exception> _failure = () => new ClockBrokeException();
    private Action<ManualTime>? _onRead;

    public override long TimestampFrequency => ticksPerSecond;

    /// <summary>A clock whose read after <paramref name="reads"/> successful ones fails, once; later reads work again.</summary>
    public static ManualTime FailingOnceAfter(int reads) => new() { _failingRead = reads + 1 };

    /// <summary>Like <see cref="FailingOnceAfter"/>, failing with an <see cref="OperationCanceledException"/>.</summary>
    public static ManualTime CancelingOnceAfter(int reads) =>
        new() { _failingRead = reads + 1, _failure = () => new OperationCanceledException("clock canceled") };

    /// <summary>
    /// A ticking clock whose reads block while <paramref name="isHeld"/> holds for the reading thread and
    /// <paramref name="release"/> is not set: a worker can be held between taking an arrival and making its call.
    /// </summary>
    public static ManualTime TickingWithReadsHeld(Func<bool> isHeld, ManualResetEventSlim release, TimeSpan perRead) =>
        new() { _perRead = perRead, _onRead = _ => { if (isHeld()) release.Wait(); } };

    /// <summary>A clock that moves on only when the thread of that name reads it, so no other thread can race it on.</summary>
    /// <param name="threadName">The thread whose reads move the clock.</param>
    /// <param name="perRead">How far each of them moves it.</param>
    /// <param name="mayPass">Holds that thread, and fails its read after 10 s of real time, while this is false for the time since the clock was made.</param>
    public static ManualTime MovedBy(string threadName, TimeSpan perRead, Func<TimeSpan, bool>? mayPass = null) => new()
    {
        _onRead = time =>
        {
            if (Thread.CurrentThread.Name != threadName) return;
            if (mayPass is not null && !SpinWait.SpinUntil(() => mayPass(time.SinceMade), TimeSpan.FromSeconds(10)))
                throw new TimeoutException("The test clock was held for 10 s.");
            time.Advance(perRead);
        },
    };

    /// <summary>Like <see cref="MovedBy"/>, but the clock stands still, without holding anyone, once <paramref name="stopped"/> holds.</summary>
    public static ManualTime MovedByUntil(string threadName, TimeSpan perRead, Func<bool> stopped) => new()
    {
        _onRead = time => { if (Thread.CurrentThread.Name == threadName && !stopped()) time.Advance(perRead); },
    };

    private TimeSpan SinceMade => TimeSpan.FromSeconds((double)(Interlocked.Read(ref _now) - Origin) / ticksPerSecond);

    /// <summary>
    /// A clock that moves on by <paramref name="perRead"/> each time it is read, so time passes while threads wait on
    /// it: what a pacer that spins to its next arrival needs.
    /// </summary>
    public static ManualTime Ticking(TimeSpan perRead, long ticksPerSecond = 1_000_000_000) => new(ticksPerSecond) { _perRead = perRead };

    public override long GetTimestamp()
    {
        if (Interlocked.Increment(ref _reads) == _failingRead) throw _failure();
        _onRead?.Invoke(this);
        if (_perRead > TimeSpan.Zero) Advance(_perRead);
        return Interlocked.Read(ref _now);
    }

    /// <summary>Timers set and not yet fired.</summary>
    public int PendingTimers
    {
        get
        {
            lock (_timersLock) return _timers.Count;
        }
    }

    public void Advance(TimeSpan by)
    {
        var now = Interlocked.Add(ref _now, Ticks(by));
        ManualTimer[] due;
        lock (_timersLock)
        {
            due = _timers.Where(timer => timer.DueAt <= now).ToArray();
            foreach (var timer in due) _timers.Remove(timer);
        }
        foreach (var timer in due) timer.Fire();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    private long Ticks(TimeSpan span) => span.Ticks * ticksPerSecond / TimeSpan.TicksPerSecond;

    /// <summary>
    /// Fires once, on a thread of its own: a test whose async workers block pool threads (on a 2-core CI runner that is
    /// the whole pool) must not starve the timer that wakes the next worker. Periodic timers are not needed by any test.
    /// </summary>
    private sealed class ManualTimer(ManualTime time, TimerCallback callback, object? state) : ITimer
    {
        public long DueAt { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (period != Timeout.InfiniteTimeSpan) throw new NotSupportedException("ManualTime has no periodic timers.");
            Unschedule();
            if (dueTime == Timeout.InfiniteTimeSpan) return true;
            if (dueTime == TimeSpan.Zero)
            {
                Fire();
                return true;
            }
            DueAt = Interlocked.Read(ref time._now) + time.Ticks(dueTime);
            lock (time._timersLock) time._timers.Add(this);
            return true;
        }

        public void Fire() => new Thread(() => callback(state)) { IsBackground = true, Name = "ManualTime timer" }.Start();

        public void Dispose() => Unschedule();

        public ValueTask DisposeAsync()
        {
            Unschedule();
            return ValueTask.CompletedTask;
        }

        private void Unschedule()
        {
            lock (time._timersLock) time._timers.Remove(this);
        }
    }
}

internal sealed class ClockBrokeException : Exception;
