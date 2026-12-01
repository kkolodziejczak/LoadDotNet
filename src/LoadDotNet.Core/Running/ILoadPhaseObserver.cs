namespace LoadDotNet.Core.Running;

/// <summary>
/// Called by <see cref="LoadPhase.Run"/> on the thread that runs it, at the
/// edges of the measured window. Every worker is started and waiting before <see cref="WindowOpening"/>, and every
/// worker has stopped or been abandoned before <see cref="WindowClosed"/>, so snapshots taken here (memory,
/// threading) cover the calls under load and not the starting and stopping of workers.
/// </summary>
public interface ILoadPhaseObserver
{
    /// <summary>All workers are ready; the first call starts right after this returns.</summary>
    void WindowOpening();

    /// <summary>The window and the drain are over; results have not been merged yet.</summary>
    void WindowClosed();
}
