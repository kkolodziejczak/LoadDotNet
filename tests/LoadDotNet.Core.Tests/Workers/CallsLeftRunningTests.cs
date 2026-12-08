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
        var phase = new LoadPhase(workload, new LoadProfile(2, TimeSpan.FromSeconds(1)), new ManualTime(), new FailsAsTheWindowOpens(), workers);

        var thrown = Assert.Throws<InvalidOperationException>(() => phase.Run(TestContext.Current.CancellationToken));

        Assert.Equal("no snapshot", thrown.Message);
        Assert.False(workers.MayBeInCalls);
        Assert.Equal(0, calls);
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
    public void A_phase_that_stops_waiting_for_its_workers_leaves_their_values_alone()
    {
        var workers = new WorkerStates(1);
        var value = new Disposable();
        workers.SetUp(new Workload.Sync(() => WorkerState.Current!.SetValue(new object(), value)));
        using var inACall = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var phase = new LoadPhase(new Workload.Sync(() =>
        {
            inACall.Set();
            release.Wait();
        }), new LoadProfile(1, TimeSpan.FromSeconds(30)), new ManualTime(), workers: workers);
        Exception? thrown = null;
        var running = new Thread(() => thrown = Record.Exception(() => phase.Run(TestContext.Current.CancellationToken)));

        running.Start();
        inACall.Wait(TestContext.Current.CancellationToken);
        running.Interrupt();
        running.Join();
        var failures = workers.DisposeValues();
        release.Set();

        Assert.IsType<ThreadInterruptedException>(thrown);
        Assert.True(workers.MayBeInCalls);
        Assert.Empty(failures);
        Assert.Equal(0, value.Disposals);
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
