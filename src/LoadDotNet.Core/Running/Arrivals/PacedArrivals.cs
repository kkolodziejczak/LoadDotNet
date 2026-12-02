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
    private readonly long _lead;
    private long _dropped;

    public PacedArrivals(LoadProfile profile, ArrivalRate rate, TimeProvider time)
    {
        _time = time;
        _schedule = new ArrivalSchedule(rate.PerSecond, profile.RampUp.TotalSeconds);
        _lead = Clock.Ticks(Lead, time);
        // Early-released arrivals sit in the queue for up to the lead: room for them on top, so the lead drops nothing.
        var queued = rate.MaxQueue > 0 ? rate.MaxQueue : Math.Max(profile.Workers, ArrivalsIn(QueueFor, rate));
        _queue = new ArrivalQueue((int)Math.Min((long)queued + ArrivalsIn(Lead, rate), int.MaxValue));
    }

    public override int Pacers => 1;

    public override long? Dropped => Interlocked.Read(ref _dropped);

    public override ArrivalCursor CursorFor(int worker) => new Cursor(_queue, _time);

    public override Task Start(StartGate gate, CancellationToken cancellationToken) =>
        DedicatedThread.Start("LoadDotNet pacer", ThreadPriority.AboveNormal, () => Pace(gate, cancellationToken));

    private static int ArrivalsIn(TimeSpan span, ArrivalRate rate) => (int)Math.Ceiling(span.TotalSeconds * rate.PerSecond);

    /// <summary>
    /// Offers every arrival due inside the window, then waits for the window's end, so a sparse schedule still spans
    /// it. Completes the queue however it ends, so no worker waits forever.
    /// </summary>
    private void Pace(StartGate gate, CancellationToken cancellationToken)
    {
        try
        {
            if (!gate.Pass()) return;
            var window = gate.Window;
            using var waiter = new PreciseWaiter(_time);
            for (long arrival = 0; !cancellationToken.IsCancellationRequested; arrival++)
            {
                var due = window.Start + Clock.Ticks(_schedule.DueSeconds(arrival), _time);
                if (due >= window.End) break;
                waiter.WaitUntil(due - _lead);
                if (!_queue.TryWrite(due)) Interlocked.Increment(ref _dropped);
            }
            if (!cancellationToken.IsCancellationRequested) waiter.WaitUntil(window.End);
        }
        finally
        {
            _queue.Complete();
        }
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
