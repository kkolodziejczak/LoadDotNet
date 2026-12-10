using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Workers;

/// <summary>Steps inside a call, each timed on its own, and pauses between them, timed as none.</summary>
public class StepTests
{
    private static readonly TimeSpan HundredMicroseconds = TimeSpan.FromTicks(1_000);
    private readonly ManualTime _time = new();

    [Fact]
    public void Each_step_is_timed_on_its_own_and_the_time_between_steps_counts_for_none()
    {
        var result = Run(new Workload.Async(async () =>
        {
            await Step("page", HundredMicroseconds);
            _time.Advance(TimeSpan.FromMilliseconds(1));
            await Step("search", 3 * HundredMicroseconds);
        }));

        Assert.Equal([(null, "page"), (null, "search")], result.Steps.Select(row => (row.User, row.Step)));
        Assert.Equal([100_000, 300_000], result.Steps.Select(row => row.LatencyNanoseconds.ValueAtPercentile(50)));
        Assert.All(result.Steps, row => Assert.Equal((result.Operations, 0), (row.Count, row.Errors)));
        Assert.Equal(1_400_000, result.LatencyNanoseconds.ValueAtPercentile(50));
    }

    [Fact]
    public void Steps_with_the_same_name_count_together()
    {
        var result = Run(new Workload.Async(async () =>
        {
            await Step("page", HundredMicroseconds);
            await Step("page", 3 * HundredMicroseconds);
        }));

        var page = Assert.Single(result.Steps);
        Assert.Equal(2 * result.Operations, page.Count);
        Assert.Equal(300_000, page.LatencyNanoseconds.Max);
    }

    [Fact]
    public void A_sync_call_can_take_steps_too()
    {
        var result = Run(new Workload.Sync(() => Step("page", HundredMicroseconds).GetAwaiter().GetResult()));

        Assert.Equal(result.Operations, Assert.Single(result.Steps).Count);
    }

    [Fact]
    public void A_step_returns_what_its_step_returned()
    {
        string? answer = null;

        Run(new Workload.Async(async () => answer = await WorkerState.Current!.Step("page", () => Task.FromResult("42"))));

        Assert.Equal("42", answer);
    }

    [Fact]
    public void A_step_that_throws_is_counted_not_timed_and_its_call_fails_with_what_it_threw()
    {
        var result = Run(new Workload.Async(async () =>
        {
            await Step("page", HundredMicroseconds);
            await WorkerState.Current!.Step("search", () =>
            {
                _time.Advance(HundredMicroseconds);
                throw new InvalidOperationException("no index");
            });
        }));

        var search = result.Steps.Single(row => row.Step == "search");
        Assert.Equal((result.Operations, result.Operations, 0), (search.Count, search.Errors, search.LatencyNanoseconds.Count));
        Assert.Equal(0, result.Steps.Single(row => row.Step == "page").Errors);
        Assert.Equal([new ErrorCount("InvalidOperationException: no index", result.Operations)], result.ErrorReasons);
    }

    [Fact]
    public void A_call_that_fails_itself_during_a_step_fails_that_step_and_no_other()
    {
        var result = Run(new Workload.Async(async () =>
        {
            await Step("before", HundredMicroseconds);
            await WorkerState.Current!.Step("checkout", () =>
            {
                WorkerState.Current.Fail("HTTP 503");
                return Task.CompletedTask;
            });
            await Step("after", HundredMicroseconds);
        }));

        Assert.Equal([0, result.Operations, 0], result.Steps.Select(row => row.Errors));
        Assert.Equal(result.Operations, result.Errors);
    }

    [Fact]
    public void Steps_that_run_at_once_in_one_call_are_each_counted()
    {
        var result = Run(new Workload.Async(async () =>
            await Task.WhenAll(Step("left", HundredMicroseconds, yields: true), Step("right", HundredMicroseconds, yields: true))));

        Assert.All(result.Steps, row => Assert.Equal(result.Operations, row.Count));
        Assert.Equal(2, result.Steps.Count);
    }

    [Fact]
    public void The_steps_of_a_mix_count_for_the_user_type_that_took_them()
    {
        var mix = new Mix(
        [
            new UserType("reader", 1, async () => await Step("page", HundredMicroseconds)),
            new UserType("buyer", 1, async () =>
            {
                await Step("page", HundredMicroseconds);
                await Step("pay", HundredMicroseconds);
            }),
        ]);

        var result = LoadPhase.Of(mix, new LoadProfile(1, TimeSpan.FromSeconds(1)), _time).Run(TestContext.Current.CancellationToken);

        Assert.Equal([("reader", null), ("reader", "page"), ("buyer", null), ("buyer", "page"), ("buyer", "pay")],
            result.Steps.Select(row => (row.User, row.Step)));
        Assert.Equal(result.Steps[0].Count, result.Steps[1].Count);
        Assert.Equal(result.Steps[2].Count, result.Steps[4].Count);
    }

    [Fact]
    public void A_step_outside_a_load_phase_just_runs_and_is_not_counted()
    {
        var workers = new WorkerStates(1);
        var ran = false;
        workers.SetUp(new Workload.Async(async () => await WorkerState.Current!.Step("login", () =>
        {
            ran = true;
            return Task.CompletedTask;
        })));

        var result = new LoadPhase(new Calls(_time).TakingAsync(HundredMicroseconds), new LoadProfile(1, TimeSpan.FromSeconds(1)), _time, workers: workers)
            .Run(TestContext.Current.CancellationToken);

        Assert.True(ran);
        Assert.Empty(result.Steps);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\u0001")]
    public void A_step_needs_a_name_with_text(string name) =>
        Assert.StartsWith("ArgumentException: A step's name needs some text", Failure(() => WorkerState.Current!.Step(name, () => Task.CompletedTask)), StringComparison.Ordinal);

    [Fact]
    public void A_pause_waits_on_the_phase_clock_and_is_timed_as_no_step()
    {
        var waitedUntilDue = false;

        var result = Run(new Workload.Async(async () =>
        {
            var pause = WorkerState.Current!.Pause(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10));
            _time.Advance(TimeSpan.FromMilliseconds(9.9));
            var early = pause.IsCompleted;
            _time.Advance(TimeSpan.FromMilliseconds(0.1));
            await pause;
            waitedUntilDue = !early;
        }));

        Assert.True(waitedUntilDue);
        Assert.Empty(result.Steps);
        Assert.Equal(10_000_000, result.LatencyNanoseconds.ValueAtPercentile(50));
    }

    [Fact]
    public void A_pause_lasts_from_its_shortest_to_its_longest()
    {
        var lengths = new List<bool>();

        Run(new Workload.Async(async () =>
        {
            var pause = WorkerState.Current!.Pause(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20));
            _time.Advance(TimeSpan.FromMilliseconds(9.9));
            lengths.Add(pause.IsCompleted);
            _time.Advance(TimeSpan.FromMilliseconds(10.1));
            await pause;
        }));

        Assert.DoesNotContain(true, lengths);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(2, 1)]
    public void A_pause_is_not_negative_and_its_longest_is_not_shorter_than_its_shortest(int shortest, int longest) =>
        Assert.StartsWith("ArgumentOutOfRangeException", Failure(() => WorkerState.Current!.Pause(TimeSpan.FromMilliseconds(shortest), TimeSpan.FromMilliseconds(longest))),
            StringComparison.Ordinal);

    /// <summary>Why a worker's setup that does this failed: the arguments are checked as a worker, outside a phase.</summary>
    private static string Failure(Func<Task> setup) =>
        Assert.Single(new WorkerStates(1).SetUp(new Workload.Async(async () => await setup()))).Reason;

    private Task Step(string name, TimeSpan cost, bool yields = false) => WorkerState.Current!.Step(name, async () =>
    {
        if (yields) await Task.Yield();
        _time.Advance(cost);
    });

    private LoadPhaseResult Run(Workload workload) =>
        new LoadPhase(workload, new LoadProfile(1, TimeSpan.FromSeconds(1)), _time).Run(TestContext.Current.CancellationToken);
}
