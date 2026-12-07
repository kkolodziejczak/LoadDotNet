using System.Globalization;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Thresholds;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Thresholds;

public class LoadThresholdTests
{
    private static readonly TimeSpan HundredMicroseconds = TimeSpan.FromTicks(1_000);
    private readonly ManualTime _time = new();

    [Theory]
    [InlineData(50)]
    [InlineData(99)]
    [InlineData(100)]
    public void A_latency_at_its_limit_passes(double percentile) =>
        Assert.Null(new LatencyLimit(percentile, HundredMicroseconds).Check(Run(new Calls(_time).Taking(HundredMicroseconds)), 1));

    [Theory]
    [InlineData(99, "p99")]
    [InlineData(100, "max")]
    public void A_latency_above_its_limit_fails_naming_the_percentile_the_value_and_the_limit(double percentile, string name)
    {
        var violation = new LatencyLimit(percentile, TimeSpan.FromMicroseconds(50)).Check(Run(new Calls(_time).Taking(HundredMicroseconds)), 1);

        Assert.NotNull(violation);
        Assert.Contains(name, violation, StringComparison.Ordinal);
        Assert.Contains("100 µs", violation, StringComparison.Ordinal);
        Assert.Contains("50 µs", violation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(90, 90)]
    [InlineData(99, 99)]
    [InlineData(100, 100)]
    public void A_latency_limit_checks_its_own_percentile(double percentile, int microseconds)
    {
        // Calls take 1, 2, ... 100 µs in turn: the n-th percentile is n µs, reported up to 0.8 % high (one bucket).
        var costs = Enumerable.Range(1, 100).Select(cost => TimeSpan.FromMicroseconds(cost)).ToArray();
        var result = Run(new Calls(_time).TakingInTurn(costs));

        Assert.Null(new LatencyLimit(percentile, TimeSpan.FromMicroseconds(microseconds * 1.01)).Check(result, 1));
        Assert.NotNull(new LatencyLimit(percentile, TimeSpan.FromMicroseconds(microseconds - 1)).Check(result, 1));
    }

    [Fact]
    public void A_latency_limit_fails_when_no_call_succeeded_since_there_is_no_latency_to_check()
    {
        var violation = new LatencyLimit(99, TimeSpan.FromSeconds(1)).Check(Run(new Calls(_time).Failing(every: 1, HundredMicroseconds)), 1);

        Assert.NotNull(violation);
        Assert.Contains("no successful call", violation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, 10_000)]
    [InlineData(2, 20_000)]
    public void Throughput_at_its_floor_passes(long operationsPerInvoke, double floor) =>
        Assert.Null(new ThroughputFloor(floor).Check(Run(new Calls(_time).Taking(HundredMicroseconds)), operationsPerInvoke));

    [Fact]
    public void Throughput_below_its_floor_fails_naming_the_value_and_the_floor()
    {
        var violation = new ThroughputFloor(12_000).Check(Run(new Calls(_time).Taking(HundredMicroseconds)), 1);

        Assert.NotNull(violation);
        Assert.Contains("10,000", violation, StringComparison.Ordinal);
        Assert.Contains("12,000", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_ratio_at_its_limit_passes() =>
        Assert.Null(new ErrorRatioLimit(0.25).Check(Run(new Calls(_time).Failing(every: 4, HundredMicroseconds)), 1));

    [Theory]
    [InlineData(0.2)]
    [InlineData(0)]
    public void An_error_ratio_above_its_limit_fails_naming_the_failed_calls(double limit)
    {
        var violation = new ErrorRatioLimit(limit).Check(Run(new Calls(_time).Failing(every: 4, HundredMicroseconds)), 1);

        Assert.NotNull(violation);
        Assert.Contains("2,500 of 10,000", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void Dropped_arrivals_above_their_limit_fail_naming_how_many()
    {
        var result = Overloaded();

        var violation = new DroppedRatioLimit(0).Check(result, 1);

        Assert.NotNull(violation);
        Assert.Contains($"{result.Dropped:N0} of 1,000 arrivals", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void Dropped_arrivals_at_their_limit_pass()
    {
        var result = Overloaded();

        Assert.Null(new DroppedRatioLimit((double)result.Dropped!.Value / 1_000).Check(result, 1));
    }

    [Fact]
    public void The_closed_model_passes_any_dropped_limit() =>
        Assert.Null(new DroppedRatioLimit(0).Check(Run(new Calls(_time).Taking(HundredMicroseconds)), 1));

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    [InlineData(double.NaN)]
    public void A_dropped_ratio_limit_is_between_zero_and_one(double limit) =>
        Assert.Contains("from 0 to 1", Assert.Throws<ArgumentOutOfRangeException>(() => new DroppedRatioLimit(limit)).Message, StringComparison.Ordinal);

    [Fact]
    public void An_error_ratio_equal_to_its_limit_passes_whatever_the_floating_point_rounding()
    {
        // 100 calls of 10 ms, 29 of them fail; 0.29 × 100 is 28.999999999999996 in doubles.
        var calls = 0;
        var workload = new Workload.Sync(() =>
        {
            _time.Advance(TimeSpan.FromMilliseconds(10));
            if (calls++ % 100 < 29) throw new InvalidOperationException("planned failure");
        });

        Assert.Null(new ErrorRatioLimit(0.29).Check(Run(workload), 1));
    }

    [Fact]
    public void A_ratio_limit_of_one_allows_every_call_to_fail_or_drop()
    {
        Assert.Null(new ErrorRatioLimit(1).Check(Run(new Calls(_time).Failing(every: 1, HundredMicroseconds)), 1));
        Assert.Null(new DroppedRatioLimit(1).Check(Overloaded(), 1));
    }

    [Fact]
    public void A_ratio_limit_just_below_one_is_not_rounded_up_to_one()
    {
        // One call in the window, and it fails: 100 % is above a limit of 0.9999999999999999.
        var result = Run(new Calls(_time).Failing(every: 1, TimeSpan.FromSeconds(1)));

        Assert.NotNull(new ErrorRatioLimit(0.9999999999999999).Check(result, 1));
    }

    [Fact]
    public void No_errors_pass_a_zero_error_limit() =>
        Assert.Null(new ErrorRatioLimit(0).Check(Run(new Calls(_time).Taking(HundredMicroseconds)), 1));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100.1, 1)]
    [InlineData(99, 0)]
    [InlineData(double.NaN, 1)]
    public void A_latency_limit_needs_a_percentile_in_range_and_a_positive_limit(double percentile, double limitMicroseconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new LatencyLimit(percentile, TimeSpan.FromMicroseconds(limitMicroseconds)));

    [Fact]
    public void A_percentile_out_of_range_says_what_is_allowed() =>
        Assert.Contains("greater than 0 and at most 100", Assert.Throws<ArgumentOutOfRangeException>(() => new LatencyLimit(0, TimeSpan.FromSeconds(1))).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData(0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_throughput_floor_is_a_positive_number(double floor) =>
        Assert.Contains("greater than zero", Assert.Throws<ArgumentOutOfRangeException>(() => new ThroughputFloor(floor)).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    [InlineData(double.NaN)]
    public void An_error_ratio_limit_is_between_zero_and_one(double limit) =>
        Assert.Contains("from 0 to 1", Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorRatioLimit(limit)).Message, StringComparison.Ordinal);

    public static TheoryData<LoadThreshold> EveryKindOfLimit =>
    [
        new LatencyLimit(99, TimeSpan.FromSeconds(1)),
        new ThroughputFloor(1),
        new ErrorRatioLimit(0),
        new DroppedRatioLimit(0),
    ];

    [Theory]
    [MemberData(nameof(EveryKindOfLimit))]
    public void A_limit_needs_a_result_to_check(LoadThreshold limit) =>
        Assert.Throws<ArgumentNullException>(() => limit.Check(null!, 1));

    [Theory]
    [InlineData(2_000, 1_000, "latency 2 ms is above the limit of 1 ms")]
    [InlineData(1_000, 999, "latency 1 ms is above the limit of 999 µs")]
    [InlineData(1, 0.5, "latency 1 µs is above the limit of 500 ns")]
    public void Latencies_read_in_the_unit_that_fits_them(int callMicroseconds, double limitMicroseconds, string expected)
    {
        var violation = new LatencyLimit(100, TimeSpan.FromMicroseconds(limitMicroseconds)).Check(Run(new Calls(_time).Taking(TimeSpan.FromMicroseconds(callMicroseconds))), 1);

        Assert.Contains(expected, violation, StringComparison.Ordinal);
    }

    [Fact]
    public void A_broken_error_limit_gives_the_share_of_failed_calls()
    {
        var violation = new ErrorRatioLimit(0.1).Check(Run(new Calls(_time).Failing(every: 4, HundredMicroseconds)), 1);

        Assert.Contains("(25%), above the limit of 10%", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void A_broken_error_limit_names_the_most_common_reason()
    {
        var violation = new ErrorRatioLimit(0.1).Check(Run(new Calls(_time).Failing(every: 4, HundredMicroseconds)), 1);

        Assert.EndsWith("above the limit of 10%. Most often: 2,500 × InvalidOperationException: planned failure", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void A_broken_dropped_limit_gives_the_share_of_dropped_arrivals()
    {
        var result = Overloaded();

        var violation = new DroppedRatioLimit(0).Check(result, 1);

        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"({(double)result.Dropped!.Value / 1_000:0.##%})"), violation, StringComparison.Ordinal);
    }

    /// <summary>1,000 arrivals in a second for one worker whose calls take 2 ms: about half are dropped.</summary>
    private static LoadPhaseResult Overloaded()
    {
        var time = ManualTime.Ticking(TimeSpan.FromTicks(10));
        var profile = new LoadProfile(1, TimeSpan.FromSeconds(1)) { Rate = new ArrivalRate(1_000) };
        return new LoadPhase(new Calls(time).Taking(TimeSpan.FromMilliseconds(2)), profile, time).Run(TestContext.Current.CancellationToken);
    }

    private LoadPhaseResult Run(Workload workload) =>
        new LoadPhase(workload, new LoadProfile(1, TimeSpan.FromSeconds(1)), _time).Run(TestContext.Current.CancellationToken);
}
