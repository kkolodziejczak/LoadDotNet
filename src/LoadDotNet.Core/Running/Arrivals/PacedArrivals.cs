namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// Open model: a pacer thread offers calls at the target rate whether or not earlier ones finished; any free worker
/// takes the next one. Each call is released <see cref="Lead"/> early and the worker spins to its due time, which
/// hides the time a parked thread takes to wake. Latency counts from the due time, so time spent queued counts too.
/// When every worker is busy and the queue is full, the arrival is dropped and counted.
/// </summary>
internal sealed class PacedArrivals : ArrivalModel
{
    private static readonly TimeSpan Lead = TimeSpan.FromMicroseconds(100);
    private static readonly TimeSpan QueueFor = TimeSpan.FromMilliseconds(10);

    private readonly TimeProvider _time;
    private readonly ArrivalSchedule _schedule;
    private readonly ArrivalQueue _queue;
    private readonly double _windowSeconds;
    private readonly long _lead;
    private long _offered;
    private long _dropped;

    public PacedArrivals(LoadProfile profile, ArrivalRate rate, TimeProvider time)
    {
        _time = time;
        _schedule = new ArrivalSchedule(rate.PerSecond, profile.RampUp.TotalSeconds);
        _windowSeconds = profile.Duration.TotalSeconds;
        _lead = Clock.Ticks(Lead, time);
        // Early-released arrivals sit in the queue for up to the lead: room for them on top, so the lead drops nothing.
        var queued = rate.MaxQueue > 0 ? rate.MaxQueue : Math.Max(profile.Workers, ArrivalsIn(QueueFor, rate));
        _queue = new ArrivalQueue((int)Math.Min((long)queued + ArrivalsIn(Lead, rate), int.MaxValue));
    }

    public override int Pacers => 1;

    public override long? Offered => Interlocked.Read(ref _offered);

    public override long? Dropped => Interlocked.Read(ref _dropped);

    public override ArrivalCursor CursorFor(int worker) => new Cursor(_queue, _time);

    public override Task Start(StartGate gate, CancellationToken cancellationToken) =>
        // Stryker disable once String : the thread name is for profilers; no behaviour depends on it.
        DedicatedThread.Start("LoadDotNet pacer", ThreadPriority.AboveNormal, () => Pace(gate, cancellationToken));

    private static int ArrivalsIn(TimeSpan span, ArrivalRate rate) => (int)Math.Ceiling(span.TotalSeconds * rate.PerSecond);

    /// <summary>
    /// Offers every arrival due inside the window, then waits for the window's end, so a sparse schedule still spans
    /// it. Cancellation ends it within one short sleep, and nothing is offered after it. Completes the queue however it
    /// ends, so no worker waits forever.
    /// </summary>
    private void Pace(StartGate gate, CancellationToken cancellationToken)
    {
        try
        {
            // Stryker disable once all : runs only when the runtime cannot start a thread; a test would need control over thread start-up.
            if (!gate.Pass()) return;
            var window = gate.Window;
            using var waiter = new PreciseWaiter(_time);
            var next = Offer(window, waiter, cancellationToken);
            if (!cancellationToken.IsCancellationRequested) CountUnoffered(next, window);
            waiter.WaitUntil(window.End, cancellationToken);
        }
        finally
        {
            _queue.Complete();
        }
    }

    /// <summary>
    /// Offers each arrival when it falls due, until the schedule leaves the window, the window is over, or the phase
    /// is cancelled. Returns the first arrival not offered.
    /// </summary>
    private long Offer(Window window, PreciseWaiter waiter, CancellationToken cancellationToken)
    {
        long arrival = 0;
        for (; DueInWindow(arrival, window, out var due) && waiter.WaitUntil(due - _lead, cancellationToken); arrival++)
        {
            // A pacer that fell behind (a rate this machine cannot offer) must not go on offering after the window.
            if (_time.GetTimestamp() >= window.End) break;
            Interlocked.Increment(ref _offered);
            if (!_queue.TryWrite(due)) Interlocked.Increment(ref _dropped);
        }
        return arrival;
    }

    /// <summary>
    /// Arrivals due in the window that the pacer did not get to before it ended: the target rate was not offered, so
    /// they count as offered and dropped, like arrivals that found the queue full.
    /// </summary>
    private void CountUnoffered(long arrival, Window window)
    {
        for (; DueInWindow(arrival, window, out _); arrival++)
        {
            Interlocked.Increment(ref _dropped);
            Interlocked.Increment(ref _offered);
        }
    }

    /// <summary>
    /// When arrival <paramref name="arrival"/> is due; false when that is not inside the window. Compared in seconds
    /// first: at a tiny rate the next due time is too far off to convert to clock ticks.
    /// </summary>
    private bool DueInWindow(long arrival, Window window, out long due)
    {
        var dueSeconds = _schedule.DueSeconds(arrival);
        // Stryker disable once Equality : due exactly at the end gives the end either way.
        due = dueSeconds < _windowSeconds ? window.Start + Clock.Ticks(dueSeconds, _time) : window.End;
        return due < window.End;
    }

    private sealed class Cursor(ArrivalQueue queue, TimeProvider time) : ArrivalCursor
    {
        private readonly BlockingWaiter _blocking = new();
        private readonly AwaitableWaiter _awaitable = new();

        public override Arrival Next(Window window, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested) return Arrival.NoMore;
            if (!queue.TryRead(out var due)) return queue.IsDrained ? Arrival.NoMore : Arrival.NotYet;
            Clock.SpinUntil(due, time);
            Due = due;
            return Arrival.Due;
        }

        public override void Wait(Window window, CancellationToken cancellationToken)
        {
            _blocking.Prepare();
            queue.Park(_blocking);
            // Stryker disable once all : only changes how long a wait spins or sleeps, not what it waits for; tests cannot see CPU use.
            _blocking.Block();
        }

        public override ValueTask WaitAsync(Window window, CancellationToken cancellationToken)
        {
            var woken = _awaitable.Prepare();
            queue.Park(_awaitable);
            return woken;
        }
    }
}
