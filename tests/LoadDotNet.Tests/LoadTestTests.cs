using System.Globalization;
using BenchmarkDotNet.Reports;
using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Tests;

/// <summary>What a user sees in BenchmarkDotNet's summary after adding [LoadTest].</summary>
public class LoadTestTests(BenchmarkRun run)
{
    public static TheoryData<string> LoadedMethods =>
    [
        "Sum", "UsesParamsAndSetup", "TakesArguments", "TakesASpan", "AwaitsTask", "CompletesSynchronously", "Call", "FailsLater", "Ramped", "Paced",
    ];

    [Theory]
    [MemberData(nameof(LoadedMethods))]
    public void A_load_row_reports_every_load_metric(string method)
    {
        var metrics = run.Load(method).Metrics;
        var openModelOnly = method == "Paced" ? [] : new[] { "LoadDotNet.Dropped" };

        Assert.All(LoadMetrics.All.Where(definition => !openModelOnly.Contains(definition.Id)), definition => Assert.True(metrics.ContainsKey(definition.Id), $"{definition.Id} missing.{Environment.NewLine}{run.Log}"));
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
    [InlineData("TakesASpan")]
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
    public void Mean_weighs_every_call_the_same_however_many_calls_a_second_had()
    {
        var report = run.Load("FastThenSlow");

        // About 10,000 calls of 0.1 ms and 100 of 10 ms: 0.2 ms per call, not the 5 ms mean of the two seconds.
        Assert.InRange(report.ResultStatistics!.Mean, 0.1e6, 0.6e6);
    }

    [Fact]
    public void An_async_call_that_fails_after_awaiting_counts_as_an_error()
    {
        var metrics = run.Load("FailsLater").Metrics;
        var operations = Value(metrics, "OpsPerSecond") * 1; // the window is 1 s

        Assert.InRange(Value(metrics, "Errors"), (operations / 2) - 1, (operations / 2) + 1);
    }

    [Fact]
    public void A_worker_stuck_in_a_call_fails_the_case_instead_of_leaving_out_its_slowest_call()
    {
        var report = run.Load("HangsOnce");

        Assert.False(report.Success);
        Assert.Contains("1 worker was still inside a call when the measured phase's drain timeout ran out", run.Log, StringComparison.Ordinal);
        Assert.Contains("[GlobalCleanup] skipped", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void Iteration_setup_is_rejected_before_the_run_and_the_case_fails()
    {
        var report = run.Load("NeedsIterationSetup");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: UsesIterationSetup\.NeedsIterationSetup: .* has \[IterationSetup\]", run.Log);
        Assert.Contains("LoadDotNet: this benchmark has [IterationSetup]", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_job_name_reads_the_same_in_every_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
        try
        {
            var job = new LoadTestAttribute { TargetRps = 0.5, Workers = 4, DurationSeconds = 0.5 }.Config.GetJobs().Single();

            Assert.Equal("Load-0.5rps-4w-0.5s", job.Id);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void A_load_job_is_named_after_its_workers_and_every_setting_changed_from_its_default() =>
        Assert.Equal("Load-2w-1s-0.2s-warmup", run.Load("Call").BenchmarkCase.Job.ResolvedId);

    [Fact]
    public void A_ramped_load_job_runs_and_its_name_shows_the_ramp_up()
    {
        var report = run.Load("Ramped");

        Assert.True(report.Success, run.Log);
        Assert.Equal("Load-4w-1s-0s-warmup-0.5s-ramp", report.BenchmarkCase.Job.ResolvedId);
    }

    [Fact]
    public void An_open_model_job_runs_every_arrival_of_its_rate_and_is_named_after_it()
    {
        var report = run.Load("Paced");

        Assert.True(report.Success, run.Log);
        Assert.Equal(1_000, Value(report.Metrics, "OpsPerSecond"));
        Assert.Equal(0, Value(report.Metrics, "Dropped"));
        Assert.Equal("Load-1000rps-4w-1s-0s-warmup", report.BenchmarkCase.Job.ResolvedId);
    }

    [Fact]
    public void A_load_test_where_every_call_fails_is_reported_as_failed_with_the_count()
    {
        var report = run.Load("Refused");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: all ([\d,]+) calls failed\. Most often: \1 × InvalidOperationException: Connection refused\.", run.Log);
    }

    [Fact]
    public void The_summary_shows_the_most_common_reason_calls_failed() =>
        Assert.Matches(@"^[\d,]+ × InvalidOperationException: Planned failure\.$", run.TopError("Call"));

    [Fact]
    public void A_case_without_errors_shows_no_reason() =>
        Assert.Equal("-", run.TopError("Sum"));

    [Fact]
    public void A_micro_benchmark_row_shows_that_top_error_does_not_apply() =>
        Assert.Equal("NA", run.TopError(run.Micro("Sum")));

    [Fact]
    public void A_call_that_fails_itself_counts_as_an_error_with_its_reason()
    {
        var metrics = run.Load("AnswersWithAnErrorStatus").Metrics;
        var operations = Value(metrics, "OpsPerSecond") * 1; // the window is 1 s

        Assert.InRange(Value(metrics, "Errors"), (operations / 2) - 1, (operations / 2) + 1);
        Assert.Matches(@"^[\d,]+ × HTTP 503$", run.TopError("AnswersWithAnErrorStatus"));
    }

    [Fact]
    public void Failing_a_call_outside_a_load_test_throws_with_the_reason()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Load.Fail("HTTP 503"));

        Assert.StartsWith("HTTP 503 (Load.Fail was called outside a load test's worker", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_log_lists_why_calls_failed() =>
        Assert.Matches(@"// LoadDotNet: errors: [\d,]+ × InvalidOperationException: Planned failure\.", run.Log);

    [Fact]
    public void The_run_leaves_no_files_behind_even_for_failed_cases() =>
        Assert.Empty(run.LeftoverResultFiles);

    [Fact]
    public void A_report_the_host_cannot_read_is_reported_instead_of_dropped() =>
        Assert.Equal("report lost", run.TopError("PassesThenSpoilsItsReport"));

    [Fact]
    public void A_case_that_passed_without_a_report_is_reported_instead_of_showing_no_result() =>
        Assert.Equal("report lost", run.TopError("PassesThenLosesItsReport"));

    [Fact]
    public void A_case_that_cannot_write_its_report_fails_and_says_where()
    {
        var report = run.Load("PassesButCannotReport");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: the report could not be written to .*loaddotnet-\w+\.json", run.Log);
    }

    [Fact]
    public void A_method_level_load_test_keeps_the_micro_benchmark()
    {
        var micro = run.Micro("Sum");

        Assert.NotNull(micro.ResultStatistics);
        Assert.DoesNotContain(micro.Metrics.Keys, id => id.StartsWith("LoadDotNet.", StringComparison.Ordinal));
    }

    private static double Value(IReadOnlyDictionary<string, Metric> metrics, string name) => metrics[$"LoadDotNet.{name}"].Value;
}
