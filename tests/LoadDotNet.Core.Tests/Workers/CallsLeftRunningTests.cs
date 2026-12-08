using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Workers;

/// <summary>Whether a worker may still be inside a call once a phase is over, which decides whether its values may be disposed.</summary>
public class CallsLeftRunningTests
{
    private static readonly TimeSpan HundredMicroseconds = TimeSpan.FromTicks(1_000);

    [Fact]
    public void No_worker_is_in_a_call_after_a_phase_that_ended()
    {
        var time = new ManualTime();
        var workers = new WorkerStates(2);

        new LoadPhase(new Calls(time).Taking(HundredMicroseconds), new LoadProfile(2, TimeSpan.FromSeconds(1)), time, workers: workers)
            .Run(TestContext.Current.CancellationToken);

        Assert.False(workers.MayBeInCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_observer_that_throws_as_the_window_opens_sends_every_worker_home_before_the_failure_leaves(bool async)
    {
        var workers = new WorkerStates(2);
        var calls = 0;
        Workload workload = async
            ? new Workload.Async(() =>
            {
                Interlocked.Increment(ref calls);
                return ValueTask.CompletedTask;
            })
            : new Workload.Sync(() => Interlocked.Increment(ref calls));
        // A clock that fails its first read: a worker let past the gate instead of sent home would read it, and fail.
        var phase = new LoadPhase(workload, new LoadProfile(2, TimeSpan.FromSeconds(1)), ManualTime.FailingOnceAfter(reads: 0), new FailsAsTheWindowOpens(), workers);

        var thrown = Assert.Throws<InvalidOperationException>(() => phase.Run(TestContext.Current.CancellationToken));

        Assert.Equal("no snapshot", thrown.Message);
        Assert.False(workers.MayBeInCalls);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void A_clock_that_fails_as_the_window_opens_sends_every_worker_home_before_the_failure_leaves()
    {
        var workers = new WorkerStates(2);

        Assert.Throws<ClockBrokeException>(() =>
            new LoadPhase(new Workload.Sync(() => { }), new LoadProfile(2, TimeSpan.FromSeconds(1)), ManualTime.FailingOnceAfter(reads: 0), workers: workers)
                .Run(TestContext.Current.CancellationToken));

        Assert.False(workers.MayBeInCalls);
    }

    [Fact]
    public void No_worker_is_in_a_call_after_a_phase_whose_worker_failed_outside_its_calls()
    {
        var clock = ManualTime.CancelingOnceAfter(reads: 3);
        var workers = new WorkerStates(1);
        // A long drain, so a slow runner's worker reaches the failing read before the phase stops waiting for it.
        var profile = new LoadProfile(1, TimeSpan.FromSeconds(1)) { DrainTimeout = TimeSpan.FromSeconds(10) };

        Assert.Throws<OperationCanceledException>(() =>
            new LoadPhase(new Calls(clock).TakingAsync(HundredMicroseconds), profile, clock, workers: workers).Run(TestContext.Current.CancellationToken));

        Assert.False(workers.MayBeInCalls);
    }

    [Fact]
    public void A_phase_whose_wait_is_interrupted_abandons_the_call_still_running_and_admits_no_other()
    {
        var workers = new WorkerStates(1);
        var value = new Disposable();
        workers.SetUp(new Workload.Sync(() => WorkerState.Current!.SetValue(new object(), value)));
        using var release = new ManualResetEventSlim();
        using var anotherCall = new ManualResetEventSlim();
        var thrown = RunInterrupted(workers, release, anotherCall);

        var failures = workers.DisposeValues();
        release.Set();

        Assert.IsType<ThreadInterruptedException>(thrown);
        Assert.True(workers.MayBeInCalls);
        Assert.Empty(failures);
        Assert.Equal(0, value.Disposals);
        // A worker still admitting calls would start one at once: the clock never reaches the window's end.
        Assert.False(anotherCall.Wait(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_later_phase_that_ends_well_does_not_make_an_interrupted_one_s_call_safe_to_clean_up()
    {
        var workers = new WorkerStates(1);
        using var release = new ManualResetEventSlim();
        using var anotherCall = new ManualResetEventSlim();
        RunInterrupted(workers, release, anotherCall);
        var time = new ManualTime();

        new LoadPhase(new Calls(time).Taking(HundredMicroseconds), new LoadProfile(1, TimeSpan.FromSeconds(1)), time, workers: workers)
            .Run(TestContext.Current.CancellationToken);
        release.Set();

        Assert.True(workers.MayBeInCalls);
    }

    /// <summary>
    /// Runs a phase whose first call waits for <paramref name="release"/>, and interrupts the thread that runs it once
    /// that call started; a later call sets <paramref name="anotherCall"/>. Returns what the phase threw.
    /// </summary>
    private static Exception? RunInterrupted(WorkerStates workers, ManualResetEventSlim release, ManualResetEventSlim anotherCall)
    {
        using var inACall = new ManualResetEventSlim();
        var calls = 0;
        var phase = new LoadPhase(new Workload.Sync(() =>
        {
            if (Interlocked.Increment(ref calls) > 1)
            {
                anotherCall.Set();
                return;
            }
            inACall.Set();
            release.Wait();
        }), new LoadProfile(1, TimeSpan.FromSeconds(30)), new ManualTime(), workers: workers);
        Exception? thrown = null;
        var running = new Thread(() => thrown = Record.Exception(() => phase.Run(TestContext.Current.CancellationToken)));

        running.Start();
        inACall.Wait(TestContext.Current.CancellationToken);
        running.Interrupt();
        running.Join();
        return thrown;
    }

    private sealed class FailsAsTheWindowOpens : ILoadPhaseObserver
    {
        public void WindowOpening() => throw new InvalidOperationException("no snapshot");

        public void WindowClosed()
        {
        }
    }

    private sealed class Disposable : IDisposable
    {
        private int _disposals;

        public int Disposals => Volatile.Read(ref _disposals);

        public void Dispose() => Interlocked.Increment(ref _disposals);
    }
}
