using System.Collections.Concurrent;
using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Workers;

/// <summary>Workers that keep their own values, set up once, across the phases of a load test.</summary>
public class WorkerStatesTests
{
    private static readonly TimeSpan HundredMicroseconds = TimeSpan.FromTicks(1_000);
    private readonly ManualTime _time = new();
    private readonly object _key = new();

    [Fact]
    public void Each_worker_sees_the_values_its_own_setup_kept()
    {
        var workers = new WorkerStates(3);
        var mismatches = 0L;

        var failures = workers.SetUp(Keeping(state => state.Index * 10));
        Run(Calling(state =>
        {
            if (!state.TryGetValue<int>(_key, out var value) || value != state.Index * 10) Interlocked.Increment(ref mismatches);
        }), workers);

        Assert.Empty(failures);
        Assert.Equal(0, mismatches);
    }

    [Fact]
    public void An_async_setup_keeps_what_it_sets_after_it_awaited()
    {
        var workers = new WorkerStates(2);
        var missing = 0L;

        workers.SetUp(new Workload.Async(async () =>
        {
            await Task.Yield();
            WorkerState.Current!.SetValue(_key, "session");
        }));
        Run(Calling(state =>
        {
            if (!state.TryGetValue<string>(_key, out var value) || value != "session") Interlocked.Increment(ref missing);
        }), workers);

        Assert.Equal(0, missing);
    }

    [Fact]
    public void A_worker_is_set_up_once_and_keeps_its_values_from_one_phase_to_the_next()
    {
        var workers = new WorkerStates(3);
        var setups = 0L;
        var setup = new Workload.Sync(() => Interlocked.Increment(ref setups));
        var counted = new ConcurrentDictionary<int, int>();

        var firstPhase = new FirstCalls(3);
        var secondPhase = new FirstCalls(3);

        workers.SetUp(setup);
        Run(Calling(state =>
        {
            state.SetValue(_key, Count(state) + 1);
            firstPhase.Arrive(state);
        }), workers);
        workers.SetUp(setup);
        Run(Calling(state =>
        {
            counted.TryAdd(state.Index, Count(state));
            secondPhase.Arrive(state);
        }), workers);

        Assert.Equal(3, setups);
        Assert.Equal([0, 1, 2], counted.Keys.Order());
        Assert.All(counted.Values, count => Assert.True(count > 0)); // what its calls of the first phase counted
    }

    [Fact]
    public void Setups_that_fail_are_reported_by_reason_and_run_again_next_time()
    {
        var workers = new WorkerStates(3);
        var setups = new ConcurrentDictionary<int, int>();
        var setup = new Workload.Sync(() =>
        {
            var state = WorkerState.Current!;
            var attempt = setups.AddOrUpdate(state.Index, 1, (_, count) => count + 1);
            if (attempt > 1) return;
            if (state.Index == 0) throw new InvalidOperationException("login refused");
            if (state.Index != 1) return;
            state.Fail("HTTP 401");
            throw new InvalidOperationException("thrown after the reason");
        });

        var first = workers.SetUp(setup);
        var second = workers.SetUp(setup);

        Assert.Equal([new ErrorCount("HTTP 401", 1), new ErrorCount("InvalidOperationException: login refused", 1)], first);
        Assert.Empty(second);
        Assert.Equal(new Dictionary<int, int> { [0] = 2, [1] = 2, [2] = 1 }, setups.ToDictionary());
    }

    [Fact]
    public void A_worker_abandoned_in_a_call_keeps_its_state_and_its_place_gets_a_new_one_to_set_up()
    {
        var workers = new WorkerStates(1);
        var setups = 0L;
        var setup = new Workload.Sync(() =>
        {
            Interlocked.Increment(ref setups);
            WorkerState.Current!.SetValue(_key, Interlocked.Read(ref setups));
        });
        var seen = new ConcurrentBag<long>();
        var calls = 0;
        var stuckForAWhile = new Workload.Sync(() =>
        {
            seen.Add(WorkerState.Current!.TryGetValue<long>(_key, out var value) ? value : -1);
            if (Interlocked.Increment(ref calls) > 1) return;
            var end = TimeProvider.System.GetTimestamp() + (TimeProvider.System.TimestampFrequency * 120 / 1_000);
            while (TimeProvider.System.GetTimestamp() < end) Thread.SpinWait(10);
        });

        workers.SetUp(setup);
        var stuck = new LoadPhase(stuckForAWhile, new LoadProfile(1, TimeSpan.FromMilliseconds(50)) { DrainTimeout = TimeSpan.Zero }, workers: workers)
            .Run(TestContext.Current.CancellationToken);
        workers.SetUp(setup);
        var laterCalls = 0;
        new LoadPhase(new Workload.Sync(() =>
            {
                if (Interlocked.Increment(ref laterCalls) == 1) seen.Add(WorkerState.Current!.TryGetValue<long>(_key, out var value) ? value : -1);
            }),
            new LoadProfile(1, TimeSpan.FromMilliseconds(20)), workers: workers).Run(TestContext.Current.CancellationToken);

        Assert.Equal(1, stuck.AbandonedWorkers);
        Assert.Equal(2, setups);
        Assert.Equal([1, 2], seen.Order()); // the stuck call with the first state, the next phase with the new one
    }

    [Fact]
    public void A_value_kept_again_replaces_the_one_before_and_one_never_kept_is_not_found()
    {
        var workers = new WorkerStates(1);
        var other = new object();
        var found = new ConcurrentBag<(bool Kept, string? Value, bool Other)>();

        workers.SetUp(new Workload.Sync(() =>
        {
            var state = WorkerState.Current!;
            state.SetValue(_key, "first");
            state.SetValue(_key, "second");
            found.Add((state.TryGetValue<string>(_key, out var value), value, state.TryGetValue<string>(other, out _)));
        }));

        Assert.Equal([(true, "second", false)], found);
    }

    [Fact]
    public void Disposing_the_values_disposes_each_one_once_and_forgets_them()
    {
        var workers = new WorkerStates(3);
        var shared = new Disposable();
        var own = new ConcurrentBag<Disposable>();
        var asyncOwn = new ConcurrentBag<AsyncDisposable>();
        workers.SetUp(new Workload.Sync(() =>
        {
            var state = WorkerState.Current!;
            state.SetValue(_key, shared);
            state.SetValue(new object(), Track(own, new Disposable()));
            state.SetValue(new object(), Track(asyncOwn, new AsyncDisposable()));
            state.SetValue(new object(), 42);
        }));

        workers.DisposeValues();
        workers.DisposeValues();

        Assert.Equal(1, shared.Disposals);
        Assert.All(own, value => Assert.Equal(1, value.Disposals));
        Assert.All(asyncOwn, value => Assert.Equal(1, value.Disposals));
        Assert.Equal(3, own.Count);
        Assert.Equal(3, asyncOwn.Count);
    }

    [Fact]
    public void A_value_that_fails_to_dispose_does_not_keep_the_others_from_being_disposed()
    {
        var workers = new WorkerStates(2);
        var own = new ConcurrentBag<Disposable>();
        workers.SetUp(new Workload.Sync(() =>
        {
            var state = WorkerState.Current!;
            state.SetValue(_key, Track(own, new Disposable()));
            state.SetValue(new object(), new Disposable(fails: true));
        }));

        var thrown = Assert.Throws<AggregateException>(workers.DisposeValues);

        Assert.StartsWith("Disposing values that workers kept failed.", thrown.Message, StringComparison.Ordinal);
        Assert.Equal(2, thrown.InnerExceptions.Count);
        Assert.All(own, value => Assert.Equal(1, value.Disposals));
    }

    [Fact]
    public void A_value_an_abandoned_worker_also_keeps_is_not_disposed_while_its_call_may_still_use_it()
    {
        var workers = new WorkerStates(1);
        var shared = new Disposable();
        var own = new Disposable();
        var setup = new Workload.Sync(() => WorkerState.Current!.SetValue(_key, shared));
        workers.SetUp(setup);
        new LoadPhase(StuckInItsFirstCall(), new LoadProfile(1, TimeSpan.FromMilliseconds(50)) { DrainTimeout = TimeSpan.Zero }, workers: workers)
            .Run(TestContext.Current.CancellationToken);
        workers.SetUp(new Workload.Sync(() =>
        {
            WorkerState.Current!.SetValue(_key, shared);
            WorkerState.Current.SetValue(new object(), own);
        }));

        workers.DisposeValues();

        Assert.Equal(0, shared.Disposals);
        Assert.Equal(1, own.Disposals);
    }

    [Fact]
    public void A_phase_needs_as_many_worker_states_as_it_has_workers()
    {
        var thrown = Assert.Throws<ArgumentException>(() => new LoadPhase(Calling(_ => { }), new LoadProfile(2, TimeSpan.FromSeconds(1)), _time, workers: new WorkerStates(3)));

        Assert.StartsWith("The phase has 2 workers but 3 worker states.", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_value_needs_a_key()
    {
        var refused = new ConcurrentBag<bool>();

        new WorkerStates(1).SetUp(new Workload.Sync(() => refused.Add(Record.Exception(() => WorkerState.Current!.SetValue<object?>(null!, null)) is ArgumentNullException)));

        Assert.Equal([true], refused);
    }

    [Fact]
    public void A_setup_is_needed_to_set_up() =>
        Assert.Throws<ArgumentNullException>(() => new WorkerStates(1).SetUp(null!));

    [Fact]
    public void There_is_at_least_one_worker() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkerStates(0));

    /// <summary>The first call spins 120 ms of real time; the others return at once.</summary>
    private static Workload.Sync StuckInItsFirstCall()
    {
        var calls = 0;
        return new Workload.Sync(() =>
        {
            if (Interlocked.Increment(ref calls) > 1) return;
            var end = TimeProvider.System.GetTimestamp() + (TimeProvider.System.TimestampFrequency * 120 / 1_000);
            while (TimeProvider.System.GetTimestamp() < end) Thread.SpinWait(10);
        });
    }

    private int Count(WorkerState state) => state.TryGetValue<int>(_key, out var count) ? count : 0;

    private Workload.Sync Keeping(Func<WorkerState, int> value) => new(() =>
    {
        var state = WorkerState.Current!;
        state.SetValue(_key, value(state));
    });

    /// <summary>Each call takes 100 µs and does <paramref name="call"/> with its worker's state.</summary>
    private Workload.Sync Calling(Action<WorkerState> call) => new(() =>
    {
        _time.Advance(HundredMicroseconds);
        call(WorkerState.Current!);
    });

    private void Run(Workload workload, WorkerStates workers) =>
        new LoadPhase(workload, new LoadProfile(workers.Count, TimeSpan.FromSeconds(1)), _time, workers: workers).Run(TestContext.Current.CancellationToken);

    private static T Track<T>(ConcurrentBag<T> bag, T value)
    {
        bag.Add(value);
        return value;
    }

    private sealed class Disposable(bool fails = false) : IDisposable
    {
        public int Disposals { get; private set; }

        public void Dispose()
        {
            Disposals++;
            if (fails) throw new InvalidOperationException("dispose failed");
        }
    }

    private sealed class AsyncDisposable : IAsyncDisposable
    {
        public int Disposals { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await Task.Yield();
            Disposals++;
        }
    }
}
