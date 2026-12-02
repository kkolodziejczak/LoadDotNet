namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// Closed model: each worker makes its next call as soon as the last one returns, until the window ends. With a
/// ramp-up, worker i of n makes its first call at i/n of it.
/// </summary>
internal sealed class BackToBackArrivals(LoadProfile profile, TimeProvider time) : ArrivalModel
{
    public override int Pacers => 0;

    public override long? Offered => null;

    public override long? Dropped => null;

    public override ArrivalCursor CursorFor(int worker) =>
        new Cursor(time, Clock.Ticks(profile.RampUp * worker / profile.Workers, time));

    public override Task Start(StartGate gate, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <param name="time">The clock calls are timed with.</param>
    /// <param name="turn">When this worker starts, in clock ticks from the start of the window.</param>
    private sealed class Cursor(TimeProvider time, long turn) : ArrivalCursor
    {
        public override Arrival Next(Window window, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested) return Arrival.NoMore;
            var now = time.GetTimestamp();
            if (now < window.Start + turn) return Arrival.NotYet;
            Due = now;
            return now < window.End ? Arrival.Due : Arrival.NoMore;
        }

        public override void Wait(Window window, CancellationToken cancellationToken) =>
            // Stryker disable once all : only changes how long a wait spins or sleeps, not what it waits for; tests cannot see CPU use.
            Clock.Delay(window.Start + turn, time, cancellationToken).GetAwaiter().GetResult();

        public override ValueTask WaitAsync(Window window, CancellationToken cancellationToken) =>
            // Stryker disable once all : only changes how long a wait spins or sleeps, not what it waits for; tests cannot see CPU use.
            new(Clock.Delay(window.Start + turn, time, cancellationToken));
    }
}
