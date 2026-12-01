using BenchmarkDotNet.Reports;
using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Tests;

/// <summary>What a user sees in BenchmarkDotNet's summary after adding [LoadTest].</summary>
public class LoadTestTests(BenchmarkRun run)
{
    public static TheoryData<string> LoadedMethods =>
    [
        "Sum", "UsesParamsAndSetup", "TakesArguments", "AwaitsTask", "CompletesSynchronously", "Call",
    ];

    [Theory]
    [MemberData(nameof(LoadedMethods))]
    public void A_load_row_reports_every_load_metric(string method)
    {
        var metrics = run.Load(method).Metrics;

        Assert.All(LoadMetrics.All, definition => Assert.True(metrics.ContainsKey(definition.Id), $"{definition.Id} missing.{Environment.NewLine}{run.Log}"));
    }

    [Theory]
    [MemberData(nameof(LoadedMethods))]
    public void Throughput_is_positive_and_percentiles_are_ordered(string method)
    {
        var metrics = run.Load(method).Metrics;

        Assert.True(Value(metrics, "OpsPerSecond") > 0);
        Assert.True(Value(metrics, "P50") <= Value(metrics, "P90"));
        Assert.True(Value(metrics, "P90") <= Value(metrics, "P99"));
        Assert.True(Value(metrics, "P99") <= Value(metrics, "Max"));
    }

    [Theory]
    [InlineData("UsesParamsAndSetup")]
    [InlineData("TakesArguments")]
    [InlineData("AwaitsTask")]
    [InlineData("CompletesSynchronously")]
    public void The_method_runs_as_BenchmarkDotNet_set_it_up(string method) =>
        Assert.Equal(0, Value(run.Load(method).Metrics, "Errors"));

    [Fact]
    public void Failed_calls_are_counted_as_errors()
    {
        var metrics = run.Load("Call").Metrics;
        var operations = Value(metrics, "OpsPerSecond") * 1; // the window is 1 s

        Assert.InRange(Value(metrics, "Errors"), (operations / 2) - 1, (operations / 2) + 1);
    }

    [Fact]
    public void Mean_is_the_mean_latency_of_one_call_not_the_time_between_calls()
    {
        var report = run.Load("OneMillisecond");

        // Each call spins 1 ms on one of 2 workers: the latency is 1 ms, the time between calls 0.5 ms.
        Assert.InRange(report.ResultStatistics!.Mean, 0.9e6, 3e6);
    }

    [Fact]
    public void A_load_test_where_every_call_fails_is_reported_as_failed_with_the_count()
    {
        var report = run.Load("Refused");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: all [\d,]+ calls failed\.", run.Log);
    }

    [Fact]
    public void The_run_leaves_no_files_behind_even_for_failed_cases() =>
        Assert.Empty(run.LeftoverResultFiles);

    [Fact]
    public void A_method_level_load_test_keeps_the_micro_benchmark()
    {
        var micro = run.Micro("Sum");

        Assert.NotNull(micro.ResultStatistics);
        Assert.DoesNotContain(micro.Metrics.Keys, id => id.StartsWith("LoadDotNet.", StringComparison.Ordinal));
    }

    private static double Value(IReadOnlyDictionary<string, Metric> metrics, string name) => metrics[$"LoadDotNet.{name}"].Value;
}
