using System.Globalization;
using LoadDotNet.Core.Reporting;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Reporting;

public class LoadReportTests
{
    private static readonly TimeSpan HundredMicroseconds = TimeSpan.FromTicks(1_000);

    [Fact]
    public void An_open_model_report_holds_every_load_metric()
    {
        var report = LoadReport.From(OneSecondOfArrivals(), operationsPerInvoke: 1);

        Assert.Equal(LoadMetrics.All.Select(metric => metric.Id).Order(), report.Metrics.Keys.Order());
    }

    [Fact]
    public void A_closed_model_report_leaves_out_dropped_arrivals_which_it_cannot_have()
    {
        var report = LoadReport.From(OneSecondOfCalls(failEvery: 4), operationsPerInvoke: 1);

        Assert.Equal(LoadMetrics.All.Select(metric => metric.Id).Where(id => id != "LoadDotNet.Dropped").Order(), report.Metrics.Keys.Order());
    }

    [Fact]
    public void Dropped_counts_the_arrivals_no_worker_could_take()
    {
        var report = LoadReport.From(OneSecondOfArrivals(), operationsPerInvoke: 1);

        Assert.Equal(1_000 - report.Metrics["LoadDotNet.OpsPerSecond"], report.Metrics["LoadDotNet.Dropped"]);
        Assert.True(report.Metrics["LoadDotNet.Dropped"] > 0);
    }

    [Fact]
    public void The_description_names_every_metric_in_its_unit()
    {
        var description = LoadReport.From(OneSecondOfCalls(failEvery: 4), operationsPerInvoke: 1).Describe();

        Assert.Equal("Ops/s 10,000, p50 100 µs, p90 100 µs, p99 100 µs, Max 100 µs, Errors 2,500", description);
    }

    [Fact]
    public void Ops_per_second_counts_every_operation_of_every_call_over_the_window()
    {
        var report = LoadReport.From(CallsFor(seconds: 2), operationsPerInvoke: 4);

        Assert.Equal(40_000, report.Metrics["LoadDotNet.OpsPerSecond"]);
    }

    [Fact]
    public void Ops_per_second_is_over_the_window_not_over_the_time_the_last_call_took_to_finish()
    {
        var time = new ManualTime();
        var slowCalls = new Calls(time).Taking(TimeSpan.FromMilliseconds(300)); // start at 0, 0.3, 0.6 and 0.9 s; the last ends at 1.2 s
        var result = new LoadPhase(slowCalls, new LoadProfile(1, TimeSpan.FromSeconds(1)), time).Run(TestContext.Current.CancellationToken);

        var report = LoadReport.From(result, operationsPerInvoke: 1);

        Assert.Equal(4, report.Metrics["LoadDotNet.OpsPerSecond"]);
    }

    [Theory]
    [InlineData("LoadDotNet.P50")]
    [InlineData("LoadDotNet.P90")]
    [InlineData("LoadDotNet.P99")]
    [InlineData("LoadDotNet.Max")]
    public void Latency_metrics_are_in_nanoseconds_per_call(string id)
    {
        var report = LoadReport.From(OneSecondOfCalls(), operationsPerInvoke: 4);

        Assert.Equal(100_000, report.Metrics[id]);
    }

    [Theory]
    [InlineData("LoadDotNet.P50", 50)]
    [InlineData("LoadDotNet.P90", 90)]
    [InlineData("LoadDotNet.P99", 99)]
    [InlineData("LoadDotNet.Max", 100)]
    public void Each_latency_metric_is_its_percentile_of_the_phase(string id, double percentile)
    {
        var time = new ManualTime();
        var costs = Enumerable.Range(1, 100).Select(microseconds => TimeSpan.FromTicks(microseconds * 10)).ToArray();
        var result = new LoadPhase(new Calls(time).TakingInTurn(costs), new LoadProfile(1, TimeSpan.FromSeconds(1)), time)
            .Run(TestContext.Current.CancellationToken);

        var report = LoadReport.From(result, operationsPerInvoke: 1);

        Assert.Equal(result.LatencyNanoseconds.ValueAtPercentile(percentile), report.Metrics[id]);
    }

    [Fact]
    public void Errors_are_the_failed_calls()
    {
        var report = LoadReport.From(OneSecondOfCalls(failEvery: 4), operationsPerInvoke: 1);

        Assert.Equal(2_500, report.Metrics["LoadDotNet.Errors"]);
    }

    [Fact]
    public void Every_metric_has_its_own_id_and_a_name_and_legend_to_show()
    {
        Assert.Equal(LoadMetrics.All.Count, LoadMetrics.All.Select(metric => metric.Id).Distinct().Count());
        Assert.All(LoadMetrics.All, metric => Assert.False(string.IsNullOrWhiteSpace(metric.DisplayName)));
        Assert.All(LoadMetrics.All, metric => Assert.False(string.IsNullOrWhiteSpace(metric.Legend)));
    }

    [Fact]
    public void Higher_throughput_is_better_while_lower_latency_and_errors_are()
    {
        var higherIsBetter = LoadMetrics.All.Where(metric => metric.HigherIsBetter).Select(metric => metric.Id);

        Assert.Equal(["LoadDotNet.OpsPerSecond"], higherIsBetter);
    }

    [Fact]
    public void A_report_needs_a_result_and_at_least_one_operation_per_call()
    {
        Assert.Throws<ArgumentNullException>(() => LoadReport.From(null!, operationsPerInvoke: 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => LoadReport.From(OneSecondOfCalls(), operationsPerInvoke: 0));
    }

    [Fact]
    public void A_report_survives_the_trip_through_json()
    {
        var report = LoadReport.From(OneSecondOfCalls(failEvery: 4), operationsPerInvoke: 1);

        Assert.True(LoadReport.TryParse(report.ToJson(), out var read));
        Assert.Equal(report.Version, read.Version);
        Assert.Equal(report.Metrics, read.Metrics);
    }

    [Fact]
    public void A_reader_ignores_what_it_does_not_know()
    {
        const string fromNewerWriter = """{"Version":2,"Metrics":{"LoadDotNet.P50":5,"LoadDotNet.Future":1},"Timeline":[1,2]}""";

        Assert.True(LoadReport.TryParse(fromNewerWriter, out var read));
        Assert.Equal(5, read.Metrics["LoadDotNet.P50"]);
    }

    [Fact]
    public void A_report_lists_the_five_most_common_reasons_for_errors()
    {
        var report = LoadReport.From(FailingWith(reasons: 7), operationsPerInvoke: 1);

        Assert.Equal(["reason 0", "reason 1", "reason 2", "reason 3", "reason 4"], report.ErrorReasons.Select(reason => reason.Reason[^8..]));
    }

    [Fact]
    public void The_errors_read_most_common_first_with_the_rest_summed_up()
    {
        var report = LoadReport.From(FailingWith(reasons: 7), operationsPerInvoke: 1);

        var listed = report.ErrorReasons.Sum(reason => reason.Count);
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"{string.Join("; ", report.ErrorReasons)}; {report.Metrics["LoadDotNet.Errors"] - listed:N0} × other reasons"),
            report.DescribeErrors());
    }

    [Fact]
    public void The_errors_of_a_report_with_one_reason_read_as_that_reason()
    {
        var report = LoadReport.From(OneSecondOfCalls(failEvery: 4), operationsPerInvoke: 1);

        Assert.Equal("2,500 × InvalidOperationException: planned failure", report.DescribeErrors());
    }

    [Fact]
    public void A_report_without_errors_describes_none()
    {
        Assert.Null(LoadReport.From(OneSecondOfCalls(), operationsPerInvoke: 1).DescribeErrors());
    }

    [Fact]
    public void The_reasons_survive_the_trip_through_json()
    {
        var report = LoadReport.From(FailingWith(reasons: 3), operationsPerInvoke: 1);

        Assert.True(LoadReport.TryParse(report.ToJson(), out var read));
        Assert.Equal(report.ErrorReasons, read.ErrorReasons);
    }

    [Theory]
    [InlineData("""{"Version":1,"Metrics":{"LoadDotNet.Errors":0}}""")]
    [InlineData("""{"Version":2,"Metrics":{"LoadDotNet.Errors":0},"ErrorReasons":null}""")]
    public void A_report_without_reasons_reads_as_one_with_none(string json)
    {
        Assert.True(LoadReport.TryParse(json, out var read));
        Assert.Empty(read.ErrorReasons);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"Metrics":{"LoadDotNet.P50":"fast"}}""")]
    public void Unreadable_input_is_reported_not_thrown(string? json) =>
        Assert.False(LoadReport.TryParse(json, out _));

    private static LoadPhaseResult OneSecondOfCalls(int failEvery = int.MaxValue) => CallsFor(seconds: 1, failEvery);

    /// <summary>1,000 arrivals in a second for one worker whose calls take 2 ms: about half are dropped.</summary>
    private static LoadPhaseResult OneSecondOfArrivals()
    {
        var time = ManualTime.Ticking(TimeSpan.FromTicks(10));
        var profile = new LoadProfile(1, TimeSpan.FromSeconds(1)) { Rate = new ArrivalRate(1_000) };
        return new LoadPhase(new Calls(time).Taking(TimeSpan.FromMilliseconds(2)), profile, time).Run(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// One worker for a second, each call taking 100 µs and failing. Reason r of n comes up n - r times in every round, so
    /// reason 0 is the most common.
    /// </summary>
    private static LoadPhaseResult FailingWith(int reasons)
    {
        var time = new ManualTime();
        var round = Enumerable.Range(0, reasons).SelectMany(reason => Enumerable.Repeat($"reason {reason}", reasons - reason)).ToArray();
        var calls = 0L;
        var workload = new Workload.Sync(() =>
        {
            time.Advance(HundredMicroseconds);
            throw new InvalidOperationException(round[calls++ % round.Length]);
        });
        return new LoadPhase(workload, new LoadProfile(1, TimeSpan.FromSeconds(1)), time).Run(TestContext.Current.CancellationToken);
    }

    /// <summary>One worker calling for the given window, each call taking 100 µs.</summary>
    private static LoadPhaseResult CallsFor(int seconds, int failEvery = int.MaxValue)
    {
        var time = new ManualTime();
        var workload = new Calls(time).Failing(failEvery, HundredMicroseconds);
        return new LoadPhase(workload, new LoadProfile(1, TimeSpan.FromSeconds(seconds)), time).Run(TestContext.Current.CancellationToken);
    }
}
