namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// Where the calls of a phase come from: the load model. A new model is one new subclass; the workers' loop and the
/// recording stay the same.
/// </summary>
internal abstract class ArrivalModel
{
    /// <summary>Threads besides the workers that must be ready before the window opens.</summary>
    public abstract int Pacers { get; }

    /// <summary>Arrivals the model offered, called or dropped; null when calls do not arrive on a schedule.</summary>
    public abstract long? Offered { get; }

    /// <summary>Picks the model a profile asks for.</summary>
    public static ArrivalModel For(LoadProfile profile, TimeProvider time) =>
        profile.Rate is { } rate ? new PacedArrivals(profile, rate, time) : new BackToBackArrivals(profile, time);

    /// <summary>The cursor of worker <paramref name="worker"/>; called once per worker, before the run.</summary>
    public abstract ArrivalCursor CursorFor(int worker);

    /// <summary>
    /// Starts whatever runs beside the workers. It passes the gate like a worker and ends with the window, or early
    /// when <paramref name="over"/> says the phase is over. Its counts are final once the task ends.
    /// </summary>
    /// <param name="gate">Opens the window.</param>
    /// <param name="over">The phase is over: drained, or cancelled.</param>
    /// <param name="cancellationToken">The caller cancelled the phase: what was not offered was not missed.</param>
    public abstract Task Start(StartGate gate, CancellationToken over, CancellationToken cancellationToken);
}
