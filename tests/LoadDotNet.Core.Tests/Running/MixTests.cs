using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Running;

/// <summary>Several user types under load at once, each visit picked by share.</summary>
public class MixTests
{
    private static readonly TimeSpan HundredMicroseconds = TimeSpan.FromTicks(1_000);
    private readonly ManualTime _time = new();

    [Fact]
    public void Each_visit_is_one_of_a_user_type_picked_by_share()
    {
        var result = Run(new Mix([User("reader", 3), User("buyer", 1)]), workers: 2);

        Assert.Equal(["reader", "buyer"], result.Steps.Select(row => row.User));
        Assert.All(result.Steps, row => Assert.Null(row.Step));
        Assert.Equal(result.Operations, result.Steps.Sum(row => row.Count));
        Assert.InRange(Visits(result, "reader") / (double)result.Operations, 0.735, 0.765);
    }

    [Fact]
    public void Each_user_type_has_its_own_visits_errors_and_latency()
    {
        var buyerVisits = 0L;
        var mix = new Mix(
        [
            User("reader", 1, cost: HundredMicroseconds),
            new UserType("buyer", 1, () =>
            {
                _time.Advance(3 * HundredMicroseconds);
                if (Interlocked.Increment(ref buyerVisits) % 2 == 0) throw new InvalidOperationException("sold out");
                return ValueTask.CompletedTask;
            }),
        ]);

        var result = Run(mix);

        var (reader, buyer) = (Row(result, "reader"), Row(result, "buyer"));
        Assert.Equal((0, 100_000), (reader.Errors, reader.LatencyNanoseconds.ValueAtPercentile(50)));
        Assert.Equal((buyer.Count / 2, 300_000), (buyer.Errors, buyer.LatencyNanoseconds.ValueAtPercentile(50)));
        Assert.Equal(buyer.Count - buyer.Errors, buyer.LatencyNanoseconds.Count);
        Assert.Equal(result.Errors, buyer.Errors);
    }

    [Fact]
    public void The_visits_and_errors_of_a_user_type_add_up_across_workers()
    {
        var mix = new Mix([User("reader", 1), new UserType("buyer", 1, () => throw new InvalidOperationException("sold out"))]);

        var result = Run(mix, workers: 2);

        var buyer = Row(result, "buyer");
        Assert.Equal((result.Errors, result.Errors), (buyer.Count, buyer.Errors));
    }

    [Fact]
    public void A_mix_of_one_user_type_makes_every_visit_its_own()
    {
        var result = Run(new Mix([User("reader", 5)]));

        Assert.Equal(result.Operations, Assert.Single(result.Steps).Count);
    }

    [Fact]
    public void The_same_mix_picks_the_same_visits_each_run()
    {
        var mix = new Mix([User("reader", 3), User("buyer", 1)]);

        var first = Run(mix);
        var second = Run(mix);

        Assert.Equal(Visits(first, "reader"), Visits(second, "reader"));
    }

    [Fact]
    public void A_workload_that_is_not_a_mix_and_takes_no_step_has_no_step_results()
    {
        var result = new LoadPhase(new Calls(_time).TakingAsync(HundredMicroseconds), Profile(1), _time).Run(TestContext.Current.CancellationToken);

        Assert.Empty(result.Steps);
    }

    [Fact]
    public void A_mix_needs_a_user_type()
    {
        var exception = Assert.Throws<ArgumentException>(() => new Mix([]));

        Assert.Contains("from 1 to 1,000 user types", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mix_has_at_most_a_thousand_user_types()
    {
        var users = Enumerable.Range(0, Mix.MaxUserTypes + 1).Select(index => User($"user {index}", 1)).ToArray();

        Assert.Throws<ArgumentException>(() => new Mix(users));
        Assert.Equal(Mix.MaxUserTypes, new Mix(users[..^1]).Users.Count);
    }

    [Fact]
    public void Each_user_type_of_a_mix_has_a_name_of_its_own()
    {
        var exception = Assert.Throws<ArgumentException>(() => new Mix([User("reader", 1), User("reader", 2)]));

        Assert.Contains("'reader'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mix_has_no_null_user_type() =>
        Assert.Contains("no null user type", Assert.Throws<ArgumentException>(() => new Mix([User("reader", 1), null!])).Message, StringComparison.Ordinal);

    [Fact]
    public void A_mix_needs_its_user_types() =>
        Assert.Throws<ArgumentNullException>(() => new Mix(null!));

    [Fact]
    public void A_user_type_needs_a_visit() =>
        Assert.Throws<ArgumentNullException>(() => new UserType("reader", 1, null!));

    [Fact]
    public void A_phase_of_a_mix_needs_the_mix() =>
        Assert.Throws<ArgumentNullException>(() => LoadPhase.Of(null!, Profile(1), _time));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(UserType.MaxShare + 1)]
    public void A_share_is_from_1_to_a_million(int share) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => User("reader", share));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void A_user_type_needs_a_name(string name) =>
        Assert.Throws<ArgumentException>(() => User(name, 1));

    private UserType User(string name, int share, TimeSpan? cost = null) => new(name, share, () =>
    {
        _time.Advance(cost ?? HundredMicroseconds);
        return ValueTask.CompletedTask;
    });

    private static long Visits(LoadPhaseResult result, string user) => Row(result, user).Count;

    private static StepResult Row(LoadPhaseResult result, string user) => result.Steps.Single(row => row.User == user && row.Step is null);

    private static LoadProfile Profile(int workers) => new(workers, TimeSpan.FromSeconds(1));

    private LoadPhaseResult Run(Mix mix, int workers = 1) =>
        LoadPhase.Of(mix, Profile(workers), _time).Run(TestContext.Current.CancellationToken);
}
