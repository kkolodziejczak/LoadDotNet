namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// Open model: a pacer thread offers calls at the shape's rate whether or not earlier ones finished; any free worker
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
    // Written by the pacer thread alone; read once its task has ended.
    private long _offered;

    public PacedArrivals(LoadProfile profile, TimeProvider time)
    {
        _time = time;
        _schedule = new ArrivalSchedule(new LoadCurve(profile.Shape));
        var peak = profile.Shape.Peak;
        _windowSeconds = profile.Duration.TotalSeconds;
        _lead = Clock.Ticks(Lead, time);
        // Early-released arrivals sit in the queue for up to the lead: room for them on top, so the lead drops nothing.
        var queued = profile.MaxQueue > 0 ? profile.MaxQueue : Math.Max(profile.Workers, ArrivalsIn(QueueFor, peak));
        _queue = new ArrivalQueue((int)Math.Min((long)queued + ArrivalsIn(Lead, peak), int.MaxValue));
    }

    public override int Pacers => 1;

    public override long? Offered => _offered;

    public override ArrivalCursor CursorFor(int worker) => new Cursor(_queue, _time);

    public override Task Start(StartGate gate, CancellationToken over, CancellationToken cancellationToken) =>
        // Stryker disable once String : the thread name is for profilers; no behaviour depends on it.
        DedicatedThread.Start("LoadDotNet pacer", ThreadPriority.AboveNormal, () => Pace(gate, over, cancellationToken));

    private static int ArrivalsIn(TimeSpan span, double perSecond) => (int)Math.Ceiling(span.TotalSeconds * perSecond);

    /// <summary>
    /// Offers every arrival due inside the window, then waits for the window's end, so a sparse schedule still spans
    /// it. Cancellation ends it within one short sleep, and nothing is offered after it. Completes the queue however it
    /// ends, so no worker waits forever.
    /// </summary>
    private void Pace(StartGate gate, CancellationToken over, CancellationToken cancellationToken)
    {
        try
        {
            // Stryker disable once Statement : runs only when the runtime cannot start a thread; a test would need control over thread start-up.
            if (!gate.Pass()) return;
            var window = gate.Window;
            using var waiter = new PreciseWaiter(_time);
            var next = Offer(window, waiter, over);
            if (!cancellationToken.IsCancellationRequested) CountUnoffered(next, window);
        }
        finally
        {
            _queue.Complete();
        }
    }

    /// <summary>
    /// Offers each arrival when it falls due, then waits for the window's end. Stops early when the phase or the window
    /// is over. Returns the first arrival not offered.
    /// </summary>
    private long Offer(Window window, PreciseWaiter waiter, CancellationToken over)
    {
        long arrival = 0;
        for (; DueInWindow(arrival, window, out var due) && waiter.WaitUntil(due - _lead, over); arrival++)
        {
            // A pacer that fell behind (a rate this machine cannot offer) must not go on offering after the window.
            if (_time.GetTimestamp() >= window.End) break;
            _offered++;
            _queue.Write(due); // refused when the queue is full: offered, never called, so dropped
        }
        waiter.WaitUntil(window.End, over);
        return arrival;
    }

    /// <summary>
    /// Arrivals due in the window that the pacer did not get to before it ended: the target rate was not offered, so
    /// they count as offered, and so as dropped, like arrivals that found the queue full. Found by bisection, since a hopeless
    /// rate misses hundreds of millions.
    /// </summary>
    private void CountUnoffered(long firstMissed, Window window)
    {
        _offered += FirstOutside(window, firstMissed) - firstMissed;
    }

    /// <summary>The first arrival, from <paramref name="from"/> on, that is not due inside the window.</summary>
    private long FirstOutside(Window window, long from)
    {
        long inside = from, outside = from, step = 1;
        while (DueInWindow(outside, window, out _))
        {
            inside = outside;
            outside += step;
            step *= 2;
        }
        while (outside - inside > 1)
        {
            var middle = inside + ((outside - inside) / 2);
            if (DueInWindow(middle, window, out _)) inside = middle;
            else outside = middle;
        }
        return outside;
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
            Clock.SpinUntil(due, time, cancellationToken);
            Due = due;
            return cancellationToken.IsCancellationRequested ? Arrival.NoMore : Arrival.Due;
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
