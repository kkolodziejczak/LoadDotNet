using BenchmarkDotNet.Engines;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Engine;

/// <summary>
/// Brackets the measured window for BenchmarkDotNet: the actual-run signals its diagnosers listen to, and the GC
/// and threading snapshots taken right at the window's edges, so starting and stopping workers is not charged to
/// the code under load.
/// </summary>
internal sealed class MeasuredWindow(IHost host) : ILoadPhaseObserver
{
    private GcStats _gcBefore;
    private GcStats _gcAfter;
    private ThreadingStats _threadingBefore;
    private ThreadingStats _threadingAfter;

    public void WindowOpening()
    {
        host.BeforeMainRun();
        LoadDotNet.Spike.Mix.Reset();
        LoadDotNet.Spike.Mix.Recording = true;
        _gcBefore = GcStats.ReadInitial();
        _threadingBefore = ThreadingStats.ReadInitial();
    }

    public void WindowClosed()
    {
        _threadingAfter = ThreadingStats.ReadFinal();
        _gcAfter = GcStats.ReadFinal();
        host.AfterMainRun();
    }

    public GcStats Gc(long operations) => (_gcAfter - _gcBefore).WithTotalOperations(operations);

    public ThreadingStats Threading(long operations) => new(
        _threadingAfter.CompletedWorkItemCount - _threadingBefore.CompletedWorkItemCount,
        _threadingAfter.LockContentionCount - _threadingBefore.LockContentionCount,
        operations);
}
