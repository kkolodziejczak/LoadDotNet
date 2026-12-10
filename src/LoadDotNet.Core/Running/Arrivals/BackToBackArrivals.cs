namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// Closed model: each worker makes its next call as soon as the last one returns, while the shape's level is above its
/// index. On a ramp up worker i starts as the level reaches i; on a ramp down it finishes its call and stops as the
/// level falls to i, and waits for the level to rise again or for the window to end.
/// </summary>
internal sealed class BackToBackArrivals(LoadProfile profile, TimeProvider time) : ArrivalModel
{
    private readonly LoadCurve _curve = new(profile.Shape);

    public override int Pacers => 0;

    public override long? Offered => null;

    public override ArrivalCursor CursorFor(int worker) => new Cursor(_curve, worker, time);

    public override Task Start(StartGate gate, CancellationToken over, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <param name="curve">The shape over time.</param>
    /// <param name="worker">This worker's index.</param>
    /// <param name="time">The clock calls are timed with.</param>
    private sealed class Cursor(LoadCurve curve, int worker, TimeProvider time) : ArrivalCursor
    {
        /// <summary>When this worker works next, in clock ticks from the start of the window; set by <see cref="Next"/>.</summary>
        private long _turn;

        public override Arrival Next(Window window, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested) return Arrival.NoMore;
            var now = time.GetTimestamp();
            // Stryker disable once Equality : at the window's end the curve has no turn left either.
            if (now >= window.End || curve.WorkerTurn(worker, Clock.Seconds(now - window.Start, time)) is not { } turn) return Arrival.NoMore;
            _turn = Clock.Ticks(turn, time);
            if (now < window.Start + _turn) return Arrival.NotYet;
            Due = now;
            return Arrival.Due;
        }

        public override void Wait(Window window, CancellationToken cancellationToken) =>
            // Stryker disable once all : only changes how long a wait spins or sleeps, not what it waits for; tests cannot see CPU use.
            Clock.Delay(window.Start + _turn, time, cancellationToken).GetAwaiter().GetResult();

        public override ValueTask WaitAsync(Window window, CancellationToken cancellationToken) =>
            // Stryker disable once all : only changes how long a wait spins or sleeps, not what it waits for; tests cannot see CPU use.
            new(Clock.Delay(window.Start + _turn, time, cancellationToken));
    }
}
