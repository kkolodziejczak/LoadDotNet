using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Running;

/// <summary>
/// The open model on clocks that move on as they are read, so time passes while the pacer and the workers wait. Counts
/// are fixed by the schedule, not by how fast the threads run: every arrival due in the window is either called or
/// dropped. Tests that expect no drops use a clock only the pacer moves, so workers cannot race it past the pacer, and
/// give the queue room for every arrival.
/// </summary>
public class OpenModelTests
{
    private static readonly ArrivalRate RoomForAll = new(1_000) { MaxQueue = 2_000 };
    private readonly ManualTime _time = ManualTime.Ticking(TimeSpan.FromMicroseconds(10));

    [Fact]
    public void Every_arrival_due_in_the_window_is_called_when_the_queue_has_room()
    {
        var time = PacerClock();
        var calls = new Calls(time);

        var result = Run(time, calls.Taking(TimeSpan.Zero), new LoadProfile(2, TimeSpan.FromSeconds(1)) { Rate = RoomForAll });

        Assert.Equal(1_000, result.Operations);
        Assert.Equal(calls.Count, result.Operations);
        Assert.Equal(0, result.Dropped);
    }

    [Fact]
    public void Async_workers_take_arrivals_too()
    {
        var time = PacerClock();
        var calls = new Calls(time);

        var result = Run(time, calls.TakingAsync(TimeSpan.Zero), new LoadProfile(2, TimeSpan.FromSeconds(1)) { Rate = RoomForAll });

        Assert.Equal(1_000, result.Operations);
        Assert.Equal(0, result.Dropped);
    }

    [Fact]
    public void A_ramp_up_raises_the_rate_linearly_and_throughput_counts_the_steady_part()
    {
        var time = PacerClock();
        // Arrivals by time t during a 2 s ramp-up to 1,000/s: 1,000 × t² / 4, so 250 in the first second, 1,000 by the second.
        var profile = new LoadProfile(2, TimeSpan.FromSeconds(4)) { Rate = new ArrivalRate(1_000) { MaxQueue = 4_000 }, RampUp = TimeSpan.FromSeconds(2) };

        var result = Run(time, new Calls(time).Taking(TimeSpan.Zero), profile);

        Assert.Equal([250, 750, 1_000, 1_000], result.Timeline.Select(second => second.Operations));
        Assert.Equal(1_000, result.OperationsPerSecond(operationsPerInvoke: 1));
    }

    [Fact]
    public void Arrivals_beyond_a_full_queue_are_dropped_and_counted()
    {
        // The only worker takes the first arrival and stays in it until the window ends. The queue holds 5, plus 1
        // for the arrival released early: 6 more run afterwards, and the remaining 993 are dropped.
        var result = RunWithWorkersStuck(1, TimeSpan.FromSeconds(1), new ArrivalRate(1_000) { MaxQueue = 5 });

        Assert.Equal(7, result.Operations);
        Assert.Equal(993, result.Dropped);
        Assert.Equal(1_000, result.Offered);
    }

    [Fact]
    public void A_rate_the_pacer_cannot_keep_up_with_counts_what_it_missed_as_dropped_and_stops_with_the_window()
    {
        // Each clock read moves time on 1 ms, so the pacer gets to about one arrival per 2 ms while 20 fall due. Going
        // on through all 1,000 would take it about 2 s past a 0.1 s window; the queue of 1 keeps the backlog small.
        var time = ManualTime.Ticking(TimeSpan.FromMilliseconds(1));
        var profile = new LoadProfile(1, TimeSpan.FromSeconds(0.1)) { Rate = new ArrivalRate(10_000) { MaxQueue = 1 } };

        var result = new LoadPhase(new Calls(time).Taking(TimeSpan.Zero), profile, time).Run(TestContext.Current.CancellationToken);

        Assert.Equal(1_000, result.Offered);
        Assert.Equal(1_000, result.Operations + result.Dropped);
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(0.3), $"The phase ran {result.Elapsed}.");
    }

    [Fact]
    public void Arrivals_the_pacer_never_got_to_count_as_dropped_even_when_the_drain_timeout_stops_it()
    {
        // The clock stands still after the first call, so the pacer never reaches the second arrival; the real drain
        // timeout ends the phase.
        var called = 0;
        var time = ManualTime.MovedByUntil("LoadDotNet pacer", TimeSpan.FromMicroseconds(1), () => Volatile.Read(ref called) > 0);
        var workload = new Workload.Sync(() => Interlocked.Increment(ref called));
        var profile = new LoadProfile(1, TimeSpan.FromMilliseconds(50)) { Rate = new ArrivalRate(1_000), DrainTimeout = TimeSpan.Zero };

        var result = new LoadPhase(workload, profile, time).Run(TestContext.Current.CancellationToken);

        Assert.Equal(50, result.Offered);
        Assert.Equal(50, result.Operations + result.Dropped);
        Assert.True(result.Dropped > 0);
    }

    [Fact]
    public void When_every_worker_breaks_the_phase_ends_at_once_and_stops_its_pacer()
    {
        // The clock stands still, so the pacer would never reach the end of the window, and it breaks for workers.
        using var never = new ManualResetEventSlim();
        long pacerReads = 0;
        var time = ManualTime.TickingWithReadsHeld(() =>
        {
            if (Thread.CurrentThread.Name?.StartsWith("LoadDotNet worker", StringComparison.Ordinal) == true) throw new ClockBrokeException();
            if (Thread.CurrentThread.Name == "LoadDotNet pacer") Interlocked.Increment(ref pacerReads);
            return false;
        }, never, TimeSpan.Zero);
        var started = TimeProvider.System.GetTimestamp();
        var phase = new LoadPhase(new Calls(time).Taking(TimeSpan.Zero), new LoadProfile(2, TimeSpan.FromSeconds(1)) { Rate = new ArrivalRate(100_000) }, time);

        Assert.Throws<ClockBrokeException>(() => phase.Run(TestContext.Current.CancellationToken));

        Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(5), "The phase waited for its pacer.");
        var readsAtEnd = Interlocked.Read(ref pacerReads);
        Assert.False(SpinWait.SpinUntil(() => Interlocked.Read(ref pacerReads) > readsAtEnd, TimeSpan.FromMilliseconds(100)), "The pacer went on.");
    }

    [Fact]
    public void A_hopeless_rate_counts_hundreds_of_millions_of_missed_arrivals_at_once()
    {
        var started = TimeProvider.System.GetTimestamp();
        var time = ManualTime.MovedBy("LoadDotNet pacer", TimeSpan.FromSeconds(100));
        var profile = new LoadProfile(1, TimeSpan.FromSeconds(60)) { Rate = new ArrivalRate(ArrivalRate.MaxPerSecond) };

        var result = new LoadPhase(new Calls(time).Taking(TimeSpan.Zero), profile, time).Run(TestContext.Current.CancellationToken);

        Assert.Equal(600_000_000, result.Offered);
        Assert.Equal(600_000_000, result.Operations + result.Dropped);
        Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(2), "Counting the missed arrivals took seconds.");
    }

    [Fact]
    public void A_free_sync_worker_starts_each_call_when_it_is_due_not_when_it_was_released()
    {
        // Each call takes 20 µs; arrivals are released 100 µs early. A call started on its due time takes at least its
        // 20 µs; one started when it was released would show about none. (A parked worker may wake late on a busy
        // machine, so there is no upper bound.)
        var result = Run(new Calls(_time).Taking(TimeSpan.FromMicroseconds(20)), new LoadProfile(2, TimeSpan.FromSeconds(0.2)) { Rate = new ArrivalRate(1_000) });

        Assert.True(result.LatencyNanoseconds.ValueAtPercentile(50) >= 20_000, $"p50 {result.LatencyNanoseconds.ValueAtPercentile(50)} ns");
    }

    [Fact]
    public void A_free_async_worker_starts_each_call_when_it_is_due_not_when_it_was_released()
    {
        var result = Run(new Calls(_time).TakingAsync(TimeSpan.FromMicroseconds(20)), new LoadProfile(2, TimeSpan.FromSeconds(0.2)) { Rate = new ArrivalRate(1_000) });

        Assert.True(result.LatencyNanoseconds.ValueAtPercentile(50) >= 20_000, $"p50 {result.LatencyNanoseconds.ValueAtPercentile(50)} ns");
    }

    [Fact]
    public void A_sparse_schedule_still_spans_the_whole_window()
    {
        // One arrival a second in a 0.5 s window: one call at the start, and the phase still lasts the half second.
        var result = Run(new Calls(_time).Taking(TimeSpan.Zero), new LoadProfile(1, TimeSpan.FromSeconds(0.5)) { Rate = new ArrivalRate(1) });

        Assert.Equal(1, result.Operations);
        Assert.True(result.Elapsed >= TimeSpan.FromSeconds(0.5), $"The phase ended after {result.Elapsed}.");
    }

    [Fact]
    public void The_default_queue_holds_10_ms_of_arrivals_plus_those_released_early()
    {
        // 50,000/s for 0.1 s and one worker stuck in its first call: the queue holds 500 (10 ms) + 5 (100 µs early).
        var result = RunWithWorkersStuck(1, TimeSpan.FromSeconds(0.1), new ArrivalRate(50_000));

        Assert.Equal(1 + 500 + 5, result.Operations);
        Assert.Equal(5_000 - 506, result.Dropped);
    }

    [Fact]
    public void The_default_queue_holds_at_least_one_arrival_per_worker()
    {
        // 100/s is 1 arrival in 10 ms, fewer than the 3 workers, so the queue holds 3, plus 1 for the arrival released
        // early. Every call made in the window lasts until the window ends: 3 run at once, 4 wait, and 3 of 10 drop.
        var result = RunWithWorkersStuck(3, TimeSpan.FromSeconds(0.1), new ArrivalRate(100));

        Assert.Equal(7, result.Operations);
        Assert.Equal(3, result.Dropped);
    }

    [Fact]
    public void Latency_counts_from_when_a_call_was_due_so_time_spent_queued_counts()
    {
        // One worker, 2 ms per call, an arrival every 1 ms: the backlog grows and calls wait in the queue first.
        var result = Run(new Calls(_time).Taking(TimeSpan.FromMilliseconds(2)), new LoadProfile(1, TimeSpan.FromSeconds(1)) { Rate = new ArrivalRate(1_000) });

        Assert.Equal(1_000, result.Operations + result.Dropped);
        Assert.True(result.Dropped > 0);
        Assert.True(result.LatencyNanoseconds.ValueAtPercentile(50) > 2_500_000, $"p50 {result.LatencyNanoseconds.ValueAtPercentile(50)} ns");
    }

    [Fact]
    public void Cancellation_stops_the_pacer_and_the_workers()
    {
        // The pacer is held 0.2 s into its second until the worker, in its 50th call, cancels the phase.
        using var cancellation = new CancellationTokenSource();
        var time = ManualTime.MovedBy("LoadDotNet pacer", TimeSpan.FromMicroseconds(10),
            passed => passed < TimeSpan.FromSeconds(0.2) || cancellation.IsCancellationRequested);
        var calls = 0;
        var workload = new Workload.Sync(() =>
        {
            if (++calls == 50) cancellation.Cancel();
        });

        var result = new LoadPhase(workload, new LoadProfile(1, TimeSpan.FromSeconds(1)) { Rate = RoomForAll }, time).Run(cancellation.Token);

        Assert.InRange(result.Operations, 50, 51);
        Assert.InRange(result.Offered!.Value, 50, 250); // a pacer that went on would offer all 1,000
    }

    [Fact]
    public void A_rate_too_low_for_a_second_arrival_in_the_window_offers_one_call_and_ends()
    {
        var started = TimeProvider.System.GetTimestamp();

        var result = Run(new Calls(_time).Taking(TimeSpan.Zero), new LoadProfile(1, TimeSpan.FromSeconds(1)) { Rate = new ArrivalRate(1e-300), DrainTimeout = TimeSpan.FromSeconds(60) });

        Assert.Equal(1, result.Operations);
        Assert.Equal(0, result.Dropped);
        Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(30), "The pacer waited for an arrival far beyond the window.");
    }

    [Fact]
    public void An_arrival_due_exactly_at_the_end_of_the_window_is_not_offered()
    {
        // 50/s after a 2 ms ramp-up: arrival 0 at 0, arrival 1 at 2 ms + 19 ms = 21 ms, the end of the window, which
        // floating point puts a hair below it.
        var time = ManualTime.Ticking(TimeSpan.FromTicks(10), ticksPerSecond: TimeSpan.TicksPerSecond);
        var profile = new LoadProfile(1, TimeSpan.FromMilliseconds(21)) { Rate = new ArrivalRate(50), RampUp = TimeSpan.FromMilliseconds(2) };

        var result = new LoadPhase(new Calls(time).Taking(TimeSpan.Zero), profile, time).Run(TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Offered);
        Assert.Equal(0, result.SteadyOperations);
    }

    [Fact]
    public void Cancellation_ends_a_sparse_schedule_without_waiting_for_its_next_arrival()
    {
        using var cancellation = new CancellationTokenSource();
        var workload = new Workload.Sync(cancellation.Cancel);
        var profile = new LoadProfile(1, TimeSpan.FromSeconds(30)) { Rate = new ArrivalRate(0.1), DrainTimeout = TimeSpan.FromSeconds(30) };
        var started = TimeProvider.System.GetTimestamp();

        var result = new LoadPhase(workload, profile).Run(cancellation.Token);

        Assert.Equal(1, result.Operations);
        Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(5), "Run waited for the next arrival, 10 s away.");
    }

    [Fact]
    public void A_worker_holding_an_arrival_when_the_caller_cancels_does_not_call_it()
    {
        // The worker is held on the clock read it waits for its arrival with; the caller cancels, then it goes on.
        using var release = new ManualResetEventSlim();
        using var held = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var time = ManualTime.TickingWithReadsHeld(
            () => Thread.CurrentThread.Name?.StartsWith("LoadDotNet worker", StringComparison.Ordinal) == true && Signalled(held), release, TimeSpan.FromTicks(10));
        var calls = 0;
        var profile = new LoadProfile(1, TimeSpan.FromSeconds(1)) { Rate = new ArrivalRate(1_000) };
        var canceller = new Thread(() =>
        {
            held.Wait(TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            release.Set();
        }) { IsBackground = true };
        canceller.Start();

        new LoadPhase(new Workload.Sync(() => Interlocked.Increment(ref calls)), profile, time).Run(cancellation.Token);
        canceller.Join();

        Assert.True(held.IsSet, "The worker was never held.");
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Without_a_drain_the_whole_window_is_still_open_when_it_is_not_a_whole_number_of_milliseconds()
    {
        // 1.9 ms: a wait cut to 1 ms closes the workers early. How late a machine ends a wait varies, so an early end
        // shows in some runs only; a correct wait never ends early.
        for (var run = 0; run < 50; run++)
        {
            var result = new LoadPhase(new Workload.Sync(() => Thread.SpinWait(1)), new LoadProfile(1, TimeSpan.FromMilliseconds(1.9)) { Rate = new ArrivalRate(1_000), DrainTimeout = TimeSpan.Zero })
                .Run(TestContext.Current.CancellationToken);

            Assert.True(result.Elapsed >= TimeSpan.FromMilliseconds(1.9), $"The phase ended after {result.Elapsed}.");
        }
    }

    [Fact]
    public void An_abandoned_worker_starts_no_queued_call_once_the_phase_is_over()
    {
        // The only worker is stuck in its first call past the drain timeout while 39 more calls wait in the queue.
        using var release = new ManualResetEventSlim();
        var calls = 0;
        var workload = new Workload.Sync(() =>
        {
            if (Interlocked.Increment(ref calls) == 1) release.Wait(TestContext.Current.CancellationToken);
        });
        var profile = new LoadProfile(1, TimeSpan.FromMilliseconds(40)) { Rate = new ArrivalRate(1_000) { MaxQueue = 80 }, DrainTimeout = TimeSpan.FromMilliseconds(10) };

        var result = new LoadPhase(workload, profile).Run(TestContext.Current.CancellationToken);
        release.Set();

        Assert.Equal(1, result.AbandonedWorkers);
        Assert.Equal(40, result.Offered);
        Assert.Equal(39, result.Dropped); // all but the call it is stuck in
        Assert.False(SpinWait.SpinUntil(() => Volatile.Read(ref calls) > 1, TimeSpan.FromMilliseconds(200)), "The abandoned worker went on calling.");
    }

    [Fact]
    public void A_worker_held_between_taking_an_arrival_and_calling_it_makes_no_call_once_the_phase_is_over()
    {
        using var release = new ManualResetEventSlim();
        using var held = new ManualResetEventSlim();
        var time = ManualTime.TickingWithReadsHeld(
            () => Thread.CurrentThread.Name?.StartsWith("LoadDotNet worker", StringComparison.Ordinal) == true && Signalled(held), release, TimeSpan.FromTicks(10));
        var calls = 0;
        var workload = new Workload.Sync(() => Interlocked.Increment(ref calls));
        var profile = new LoadProfile(1, TimeSpan.FromMilliseconds(100)) { Rate = new ArrivalRate(1_000), DrainTimeout = TimeSpan.FromMilliseconds(10) };

        var result = new LoadPhase(workload, profile, time, new ReleaseOnceClosed(release, () => Volatile.Read(ref calls) > 0)).Run(TestContext.Current.CancellationToken);
        Assert.True(held.IsSet, "The worker was never held.");

        Assert.Equal(0, result.Operations);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void An_async_worker_held_between_taking_an_arrival_and_calling_it_makes_no_call_once_the_phase_is_over()
    {
        // Async workers run on pool threads; the phase runs on a thread of its own, so only workers are held.
        using var release = new ManualResetEventSlim();
        using var held = new ManualResetEventSlim();
        var time = ManualTime.TickingWithReadsHeld(() => Thread.CurrentThread.IsThreadPoolThread && Signalled(held), release, TimeSpan.FromTicks(10));
        var calls = 0;
        var workload = new Workload.Async(() =>
        {
            Interlocked.Increment(ref calls);
            return ValueTask.CompletedTask;
        });
        var profile = new LoadProfile(1, TimeSpan.FromMilliseconds(100)) { Rate = new ArrivalRate(1_000), DrainTimeout = TimeSpan.FromMilliseconds(10) };
        var cancellationToken = TestContext.Current.CancellationToken;
        LoadPhaseResult? result = null;
        var runner = new Thread(() => result = new LoadPhase(workload, profile, time, new ReleaseOnceClosed(release, () => Volatile.Read(ref calls) > 0)).Run(cancellationToken)) { IsBackground = true };

        runner.Start();
        runner.Join();
        Assert.True(held.IsSet, "The worker was never held.");

        Assert.Equal(0, result!.Operations);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void An_arrival_is_not_released_after_its_due_time_so_the_last_one_still_makes_the_window()
    {
        // The last of 2,000 arrivals is due 50 µs before the window ends: released 100 µs late it would be missed.
        var time = ManualTime.MovedBy("LoadDotNet pacer", TimeSpan.FromMicroseconds(1));
        var profile = new LoadProfile(1, TimeSpan.FromSeconds(0.1)) { Rate = new ArrivalRate(20_000) { MaxQueue = 4_000 } };

        var result = new LoadPhase(new Calls(time).Taking(TimeSpan.Zero), profile, time).Run(TestContext.Current.CancellationToken);

        Assert.Equal(2_000, result.Operations);
        Assert.Equal(0, result.Dropped);
    }

    [Fact]
    public void An_arrival_the_pacer_reaches_exactly_at_the_end_of_the_window_is_not_offered()
    {
        // Each pacer read takes 50 ms: the first wait ends at 50 ms, the next read is the end of the 100 ms window.
        var time = ManualTime.MovedBy("LoadDotNet pacer", TimeSpan.FromMilliseconds(50));
        var profile = new LoadProfile(1, TimeSpan.FromSeconds(0.1)) { Rate = new ArrivalRate(10) };

        var result = new LoadPhase(new Calls(time).Taking(TimeSpan.Zero), profile, time).Run(TestContext.Current.CancellationToken);

        Assert.Equal(0, result.Operations);
        Assert.Equal(1, result.Dropped);
    }

    [Fact]
    public void Async_calls_never_run_on_the_pacer_thread()
    {
        var time = ManualTime.MovedBy("LoadDotNet pacer", TimeSpan.FromMicroseconds(10));
        var onPacer = 0;
        var workload = new Workload.Async(() =>
        {
            if (Thread.CurrentThread.Name == "LoadDotNet pacer") Interlocked.Increment(ref onPacer);
            return ValueTask.CompletedTask;
        });

        var result = new LoadPhase(workload, new LoadProfile(1, TimeSpan.FromSeconds(0.5)) { Rate = new ArrivalRate(100) }, time)
            .Run(TestContext.Current.CancellationToken);

        Assert.True(result.Operations > 0);
        Assert.Equal(0, onPacer);
    }

    [Fact]
    public void The_closed_model_reports_no_drops() =>
        Assert.Null(Run(new Calls(_time).Taking(TimeSpan.FromMilliseconds(1)), new LoadProfile(1, TimeSpan.FromSeconds(1))).Dropped);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(ArrivalRate.MaxPerSecond + 1)]
    [InlineData(double.NaN)]
    public void A_rate_is_positive_and_at_most_the_maximum(double perSecond) =>
        Assert.Contains("greater than 0 and at most", Assert.Throws<ArgumentOutOfRangeException>(() => new ArrivalRate(perSecond)).Message, StringComparison.Ordinal);

    [Fact]
    public void The_highest_rate_is_allowed() =>
        Assert.Equal(ArrivalRate.MaxPerSecond, new ArrivalRate(ArrivalRate.MaxPerSecond).PerSecond);

    [Fact]
    public void A_queue_limit_is_not_negative() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArrivalRate(1) { MaxQueue = -1 });

    /// <summary>
    /// Every call made in the window lasts until it ends. Only the pacer moves the clock, and it is held half an
    /// arrival after each of the first <paramref name="workers"/> arrivals until that call has begun: the workers are
    /// all busy before any arrival has to wait.
    /// </summary>
    private static LoadPhaseResult RunWithWorkersStuck(int workers, TimeSpan window, ArrivalRate rate)
    {
        var begun = 0;
        var gap = 1 / rate.PerSecond;
        // Arrivals are released up to 100 µs early, so at high rates more than one may be out before the first call begins.
        var firstCheck = Math.Max(gap, 0.0002);
        var time = ManualTime.MovedBy("LoadDotNet pacer", TimeSpan.FromMicroseconds(10), passed =>
            Volatile.Read(ref begun) >= Math.Min(workers, (int)((passed.TotalSeconds + (firstCheck / 2)) / firstCheck)));
        var start = time.GetTimestamp();
        var workload = new Workload.Sync(() =>
        {
            Interlocked.Increment(ref begun);
            while (time.GetElapsedTime(start) < window) Thread.SpinWait(10);
        });
        return new LoadPhase(workload, new LoadProfile(workers, window) { Rate = rate }, time).Run(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Releases the held worker right after the workers were closed and before anything is cancelled, then gives it
    /// time to make a call it must not make.
    /// </summary>
    private sealed class ReleaseOnceClosed(ManualResetEventSlim release, Func<bool> called) : ILoadPhaseObserver
    {
        public void WindowOpening()
        {
        }

        public void WindowClosed()
        {
            release.Set();
            SpinWait.SpinUntil(called, TimeSpan.FromMilliseconds(300));
        }
    }

    private static bool Signalled(ManualResetEventSlim signal)
    {
        signal.Set();
        return true;
    }

    private static ManualTime PacerClock() => ManualTime.MovedBy("LoadDotNet pacer", TimeSpan.FromMicroseconds(10));

    private static LoadPhaseResult Run(ManualTime time, Workload workload, LoadProfile profile) =>
        new LoadPhase(workload, profile, time).Run(TestContext.Current.CancellationToken);

    private LoadPhaseResult Run(Workload workload, LoadProfile profile, CancellationToken? cancellationToken = null) =>
        new LoadPhase(workload, profile, _time).Run(cancellationToken ?? TestContext.Current.CancellationToken);
}
