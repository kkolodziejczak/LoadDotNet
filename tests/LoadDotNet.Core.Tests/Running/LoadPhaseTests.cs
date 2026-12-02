using System.Collections.Concurrent;
using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Running;

public class LoadPhaseTests
{
    private static readonly TimeSpan HundredMicroseconds = TimeSpan.FromTicks(1_000);
    private readonly ManualTime _time = new();

    [Fact]
    public void A_worker_calls_back_to_back_until_the_window_ends()
    {
        var calls = new Calls(_time);

        var result = Run(calls.Taking(HundredMicroseconds), seconds: 2);

        Assert.Equal(20_000, result.Operations);
        Assert.Equal(calls.Count, result.Operations);
    }

    [Fact]
    public void An_async_worker_calls_back_to_back_until_the_window_ends()
    {
        var calls = new Calls(_time);

        var result = Run(calls.TakingAsync(HundredMicroseconds));

        Assert.Equal(10_000, result.Operations);
        Assert.Equal(calls.Count, result.Operations);
    }

    [Fact]
    public void Latency_is_the_time_each_call_took()
    {
        var result = Run(new Calls(_time).Taking(HundredMicroseconds));

        Assert.Equal(100_000, result.LatencyNanoseconds.ValueAtPercentile(50));
        Assert.Equal(100_000, result.LatencyNanoseconds.Max);
    }

    [Fact]
    public void Latency_and_timeline_are_in_nanoseconds_and_seconds_whatever_the_clock_ticks_in()
    {
        var windowsLikeClock = new ManualTime(ticksPerSecond: 10_000_000);
        var phase = new LoadPhase(new Calls(windowsLikeClock).Taking(HundredMicroseconds), new LoadProfile(1, TimeSpan.FromSeconds(2)), windowsLikeClock);

        var result = phase.Run(TestContext.Current.CancellationToken);

        Assert.Equal(100_000, result.LatencyNanoseconds.ValueAtPercentile(50));
        Assert.Equal([10_000, 10_000], result.Timeline.Select(second => second.Operations));
    }

    [Fact]
    public void Sync_errors_are_counted_not_timed()
    {
        var calls = new Calls(_time);

        var result = Run(calls.Failing(every: 4, HundredMicroseconds), workers: 3);

        AssertErrorsCountedNotTimed(calls, result);
    }

    [Fact]
    public void Async_errors_are_counted_not_timed()
    {
        var calls = new Calls(_time);

        var result = Run(calls.FailingAsync(every: 4, HundredMicroseconds), workers: 3);

        AssertErrorsCountedNotTimed(calls, result);
    }

    [Fact]
    public void Each_sync_worker_calls_from_its_own_dedicated_thread()
    {
        var threads = new ConcurrentDictionary<int, bool>();
        using var allEntered = new CountdownEvent(4);
        var ranTogether = true;
        var workload = new Workload.Sync(() =>
        {
            if (threads.TryAdd(Environment.CurrentManagedThreadId, Thread.CurrentThread.IsThreadPoolThread))
            {
                allEntered.Signal();
                ranTogether &= allEntered.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken); // all 4 run at once
            }
            _time.Advance(HundredMicroseconds);
        });

        Run(workload, workers: 4);

        Assert.Equal(4, threads.Count);
        Assert.True(ranTogether);
        Assert.DoesNotContain(true, threads.Values);
    }

    [Fact]
    public void Async_workers_call_concurrently()
    {
        var entered = 0;
        var allEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var workload = new Workload.Async(async () =>
        {
            if (Interlocked.Increment(ref entered) == 4) allEntered.SetResult();
            await allEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken); // only if all 4 are in a call at once
            _time.Advance(HundredMicroseconds);
        });

        var result = Run(workload, workers: 4);

        Assert.True(result.Operations >= 4);
        Assert.Equal(0, result.Errors);
    }

    [Fact]
    public void A_window_of_a_second_and_a_half_ends_halfway_through_its_second_second()
    {
        var result = Run(new Calls(_time).Taking(HundredMicroseconds), seconds: 1.5);

        Assert.Equal([10_000, 5_000], result.Timeline.Select(second => second.Operations));
    }

    [Fact]
    public void The_observer_sees_the_window_open_before_the_first_call_and_close_after_the_last()
    {
        var calls = new Calls(_time);
        var observer = new CallCountAtWindowEdges(calls);
        var phase = new LoadPhase(calls.Taking(HundredMicroseconds), new LoadProfile(3, TimeSpan.FromSeconds(1)), _time, observer);

        var result = phase.Run(TestContext.Current.CancellationToken);

        Assert.Equal(0, observer.AtOpening);
        Assert.Equal(result.Operations, observer.AtClosing);
    }

    [Fact]
    public void Calls_still_running_get_ten_seconds_to_finish_by_default() =>
        Assert.Equal(TimeSpan.FromSeconds(10), new LoadProfile(1, TimeSpan.FromSeconds(1)).DrainTimeout);

    [Fact]
    public void Worker_threads_never_keep_the_process_alive_and_are_named_for_profilers()
    {
        (bool IsBackground, string? Name) worker = default;
        var workload = new Workload.Sync(() =>
        {
            worker = (Thread.CurrentThread.IsBackground, Thread.CurrentThread.Name);
            _time.Advance(HundredMicroseconds);
        });

        Run(workload);

        Assert.True(worker.IsBackground);
        Assert.StartsWith("LoadDotNet worker", worker.Name, StringComparison.Ordinal);
    }

    [Fact]
    public void The_timeline_counts_each_second_by_when_its_calls_started()
    {
        var result = Run(new Calls(_time).Failing(every: 2, HundredMicroseconds), seconds: 2);

        var second = new TimelineSecond(Operations: 10_000, Successes: 5_000, SuccessLatencyNanoseconds: 5_000 * 100_000);
        Assert.Equal([second, second], result.Timeline);
    }

    [Fact]
    public void Cancellation_stops_a_worker_before_its_next_call()
    {
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        var workload = new Workload.Sync(() =>
        {
            _time.Advance(HundredMicroseconds);
            if (++calls == 50) cancellation.Cancel();
        });

        var result = Run(workload, cancellationToken: cancellation.Token);

        Assert.Equal(50, result.Operations);
    }

    [Fact]
    public void A_worker_stuck_in_a_call_is_abandoned_after_the_drain_timeout_and_its_calls_left_out()
    {
        using var gate = new ManualResetEventSlim();
        var stuckThread = 0;
        var stuckThreadCalls = 0;
        long healthyCalls = 0;
        var workload = new Workload.Sync(() =>
        {
            var thread = Environment.CurrentManagedThreadId;
            var first = Interlocked.CompareExchange(ref stuckThread, thread, 0);
            if (first != 0 && first != thread)
                Interlocked.Increment(ref healthyCalls);
            else if (++stuckThreadCalls == 2)
                gate.Wait(); // completes one call, then hangs in the second
        });
        var profile = new LoadProfile(workers: 2, TimeSpan.FromMilliseconds(50)) { DrainTimeout = TimeSpan.FromMilliseconds(50) };

        try
        {
            var result = new LoadPhase(workload, profile).Run(TestContext.Current.CancellationToken);

            Assert.Equal(1, result.AbandonedWorkers);
            Assert.Equal(Interlocked.Read(ref healthyCalls), result.Operations);
        }
        finally
        {
            gate.Set();
        }
    }

    [Fact]
    public void With_a_ramp_up_each_sync_worker_starts_at_its_share_of_the_ramp()
    {
        var turns = new RampTurns(_time);

        RunRamped(new Workload.Sync(() => turns.Call(Environment.CurrentManagedThreadId)));

        turns.AssertEachStartedOnTime();
    }

    [Fact]
    public void With_a_ramp_up_each_async_worker_starts_at_its_share_of_the_ramp()
    {
        // Set outside any async method, the value flows back into the worker that made the call and stays with it.
        var worker = new AsyncLocal<object?>();
        var turns = new RampTurns(_time);

        RunRamped(new Workload.Async(() =>
        {
            turns.Call(worker.Value ??= new object());
            return ValueTask.CompletedTask;
        }));

        turns.AssertEachStartedOnTime();
    }

    [Fact]
    public void Throughput_counts_only_the_calls_after_the_ramp_up()
    {
        // The first 5,000 calls take 200 µs (the ramp's 1 s), the next ones 100 µs: 10,000 calls in the steady second.
        var costs = Enumerable.Repeat(TimeSpan.FromTicks(2_000), 5_000).Concat(Enumerable.Repeat(HundredMicroseconds, 10_000)).ToArray();
        var profile = new LoadProfile(workers: 1, TimeSpan.FromSeconds(2)) { RampUp = TimeSpan.FromSeconds(1) };

        var result = new LoadPhase(new Calls(_time).TakingInTurn(costs), profile, _time).Run(TestContext.Current.CancellationToken);

        Assert.Equal(15_000, result.Operations);
        Assert.Equal(10_000, result.OperationsPerSecond(operationsPerInvoke: 1));
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(2)]
    public void A_ramp_up_is_not_negative_and_ends_before_the_window(double seconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new LoadProfile(1, TimeSpan.FromSeconds(2)) { RampUp = TimeSpan.FromSeconds(seconds) });

    [Fact]
    public void A_failure_of_one_worker_is_thrown_even_while_another_worker_is_stuck_in_a_call()
    {
        using var release = new ManualResetEventSlim();
        var stuck = 0;
        var brokenClock = ManualTime.FailingOnceAfter(reads: 20);
        var workload = new Workload.Sync(() =>
        {
            if (Interlocked.CompareExchange(ref stuck, 1, 0) == 0) release.Wait(TestContext.Current.CancellationToken);
            else brokenClock.Advance(HundredMicroseconds);
        });
        var profile = new LoadProfile(workers: 2, TimeSpan.FromSeconds(1)) { DrainTimeout = TimeSpan.FromMilliseconds(100) };

        try
        {
            Assert.Throws<ClockBrokeException>(() => new LoadPhase(workload, profile, brokenClock).Run(TestContext.Current.CancellationToken));
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public void A_call_still_running_when_the_drain_timeout_ends_is_abandoned_even_if_it_returns_moments_later()
    {
        // The window is 50 ms with no drain; the one call takes 120 ms, so it returns 70 ms past the cut-off.
        var calls = 0;
        var workload = new Workload.Sync(() =>
        {
            if (Interlocked.Increment(ref calls) > 1) return;
            var end = TimeProvider.System.GetTimestamp() + (TimeProvider.System.TimestampFrequency * 120 / 1_000);
            while (TimeProvider.System.GetTimestamp() < end) Thread.SpinWait(10);
        });
        var profile = new LoadProfile(1, TimeSpan.FromMilliseconds(50)) { DrainTimeout = TimeSpan.Zero };

        var result = new LoadPhase(workload, profile).Run(TestContext.Current.CancellationToken);

        Assert.Equal(1, result.AbandonedWorkers);
        Assert.Equal(0, result.Operations);
    }

    [Fact]
    public void A_cancellation_that_escapes_a_worker_outside_its_calls_is_thrown_from_run()
    {
        var clock = ManualTime.CancelingOnceAfter(reads: 3);

        Assert.Throws<OperationCanceledException>(() =>
            new LoadPhase(new Calls(clock).TakingAsync(HundredMicroseconds), new LoadProfile(1, TimeSpan.FromSeconds(1)) { DrainTimeout = TimeSpan.FromMilliseconds(100) }, clock)
                .Run(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_worker_whose_turn_passes_while_it_prepares_to_wait_for_it_starts_at_once()
    {
        // Only worker 1 moves the clock, 10 ms per read. Its turn is at 15 ms: it sees 10 ms, and by the time it sets up
        // its wait the clock says 20 ms.
        var time = ManualTime.MovedBy("LoadDotNet worker 1", TimeSpan.FromMilliseconds(10));
        using var second = new ManualResetEventSlim();
        var workload = new Workload.Sync(() =>
        {
            if (Thread.CurrentThread.Name == "LoadDotNet worker 1") second.Set();
            else second.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            time.Advance(TimeSpan.FromSeconds(2));
        });
        var profile = new LoadProfile(workers: 2, TimeSpan.FromSeconds(1)) { RampUp = TimeSpan.FromMilliseconds(30) };

        var result = new LoadPhase(workload, profile, time).Run(TestContext.Current.CancellationToken);

        Assert.Equal(2, result.Operations);
    }

    [Fact]
    public void Only_the_async_worker_stuck_in_a_call_is_abandoned_not_one_that_finished_its_calls()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;
        var workload = new Workload.Async(async () =>
        {
            if (Interlocked.Increment(ref entered) == 1) await release.Task;
            else await Task.Yield();
        });
        var profile = new LoadProfile(workers: 2, TimeSpan.FromMilliseconds(50)) { DrainTimeout = TimeSpan.FromMilliseconds(50) };

        var result = new LoadPhase(workload, profile).Run(TestContext.Current.CancellationToken);
        release.SetResult();

        Assert.Equal(1, result.AbandonedWorkers);
        Assert.True(result.Operations > 0);
    }

    [Fact]
    public void A_phase_runs_once()
    {
        var phase = new LoadPhase(new Calls(_time).Taking(HundredMicroseconds), new LoadProfile(1, TimeSpan.FromSeconds(1)), _time);
        phase.Run(TestContext.Current.CancellationToken);

        var rerun = Assert.Throws<InvalidOperationException>(() => phase.Run(TestContext.Current.CancellationToken));
        Assert.Contains("once", rerun.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failure_of_the_engine_itself_is_thrown_from_run_not_lost_on_a_worker_thread()
    {
        var brokenClock = ManualTime.FailingOnceAfter(reads: 3); // the window's start, then a worker's reads
        var phase = new LoadPhase(new Calls(brokenClock).Taking(HundredMicroseconds), new LoadProfile(1, TimeSpan.FromSeconds(1)), brokenClock);

        Assert.Throws<ClockBrokeException>(() => phase.Run(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_phase_needs_a_workload_and_a_profile()
    {
        var profile = new LoadProfile(1, TimeSpan.FromSeconds(1));

        Assert.Throws<ArgumentNullException>(() => new LoadPhase(null!, profile));
        Assert.Throws<ArgumentNullException>(() => new LoadPhase(new Calls(_time).Taking(HundredMicroseconds), null!));
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 0)]
    [InlineData(1, 1, -1)]
    public void A_profile_without_workers_window_or_with_a_negative_drain_timeout_is_rejected(int workers, double seconds, double drainSeconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new LoadProfile(workers, TimeSpan.FromSeconds(seconds)) { DrainTimeout = TimeSpan.FromSeconds(drainSeconds) });

    private LoadPhaseResult Run(Workload workload, int workers = 1, double seconds = 1, CancellationToken? cancellationToken = null) =>
        new LoadPhase(workload, new LoadProfile(workers, TimeSpan.FromSeconds(seconds)), _time)
            .Run(cancellationToken ?? TestContext.Current.CancellationToken);

    /// <summary>4 workers, a 1 s ramp-up in a 2 s window: a worker starts every 250 ms.</summary>
    private void RunRamped(Workload workload) =>
        new LoadPhase(workload, new LoadProfile(workers: 4, TimeSpan.FromSeconds(2)) { RampUp = TimeSpan.FromSeconds(1) }, _time)
            .Run(TestContext.Current.CancellationToken);

    /// <summary>
    /// Records when each worker made its first call. Each call takes 100 µs, but before it moves the shared clock on it
    /// waits until every worker that is due has started: otherwise the running workers could race the clock far past
    /// a worker that is still waking up.
    /// </summary>
    private sealed class RampTurns(ManualTime time)
    {
        private const long Turn = 250_000_000;
        private static readonly TimeSpan MaxCreep = TimeSpan.FromMilliseconds(1);
        private readonly ConcurrentDictionary<object, long> _starts = new();
        private long _origin = -1;

        public void Call(object worker)
        {
            var now = time.GetTimestamp();
            if (_starts.TryAdd(worker, now)) Interlocked.CompareExchange(ref _origin, now, -1);
            var due = Math.Min(4, ((now - Interlocked.Read(ref _origin)) / Turn) + 1);
            // A timer due "in x" counts from when it was created, which can be well after the worker read the clock if
            // its thread was preempted while the others raced the clock on. Creep the clock forward, doubling the step
            // each real millisecond up to 1 ms, until that late timer fires: the wait always ends, lateness stays small,
            // and a slow machine cannot creep the clock past the window before the worker wakes.
            var creep = TimeSpan.FromTicks(10);
            while (!SpinWait.SpinUntil(() => _starts.Count >= due, TimeSpan.FromMilliseconds(1)))
            {
                time.Advance(creep);
                creep = creep < MaxCreep ? creep * 2 : MaxCreep;
            }
            time.Advance(HundredMicroseconds);
        }

        public void AssertEachStartedOnTime()
        {
            var starts = _starts.Values.Order().ToArray();
            Assert.Equal(4, starts.Length);
            Assert.All(starts.Select((start, worker) => start - starts[0] - (worker * Turn)), late => Assert.InRange(late, 0, Turn - 1)); // never early, never a whole turn late
        }
    }

    private sealed class CallCountAtWindowEdges(Calls calls) : ILoadPhaseObserver
    {
        public long AtOpening { get; private set; } = -1;

        public long AtClosing { get; private set; } = -1;

        public void WindowOpening() => AtOpening = calls.Count;

        public void WindowClosed() => AtClosing = calls.Count;
    }

    private static void AssertErrorsCountedNotTimed(Calls calls, LoadPhaseResult result)
    {
        Assert.True(calls.Failures > 0);
        Assert.Equal(calls.Failures, result.Errors);
        Assert.Equal(calls.Count, result.Operations);
        Assert.Equal(result.Operations - result.Errors, result.LatencyNanoseconds.Count);
    }
}
