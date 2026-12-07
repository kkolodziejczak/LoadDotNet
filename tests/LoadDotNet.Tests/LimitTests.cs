using LoadDotNet.Tests.Benchmarks;

namespace LoadDotNet.Tests;

/// <summary>What a user sees when a load profile sets limits, or breaks the ones it has by default.</summary>
public class LimitTests(BenchmarkRun run)
{
    [Fact]
    public void A_latency_above_its_limit_fails_the_case_and_says_by_how_much()
    {
        var report = run.Load("TakesOneMillisecond");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: p99 latency [\d.,]+ ms is above the limit of 500 µs\. \(MaxP99Milliseconds = 0\.5\)", run.Log);
    }

    [Fact]
    public void A_failed_call_fails_the_case_by_default()
    {
        var report = run.Load("MostlyWorks");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: [\d,]+ of [\d,]+ calls failed \([\d.]+%\), above the limit of 0%\. Most often: [\d,]+ × InvalidOperationException: .+ \(MaxErrorRatio = 0\)", run.Log);
    }

    [Fact]
    public void A_case_that_failed_for_its_errors_still_shows_why_in_the_summary() =>
        Assert.Matches(@"^[\d,]+ × InvalidOperationException: Planned failure\.$", run.TopError("MostlyWorks"));

    [Fact]
    public void A_case_where_every_call_failed_shows_why_in_the_summary() =>
        Assert.Matches(@"^[\d,]+ × InvalidOperationException: Connection refused\.$", run.TopError("Refused"));

    [Fact]
    public void A_dropped_arrival_fails_an_open_model_case_by_default()
    {
        var report = run.Load("TakesFiveMilliseconds");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: [\d,]+ of 500 arrivals were dropped \([\d.]+%\) because every worker was busy and the queue was full, the pacer could not keep up, or the phase was over first, above the limit of 0%\. \(MaxDroppedRatio = 0\)", run.Log);
    }

    [Fact]
    public void The_numbers_of_a_failed_case_are_still_in_the_log() =>
        Assert.Matches(@"// LoadDotNet: Workers=1, DurationSeconds=0\.5, WarmupSeconds=0, MaxP99Milliseconds=0\.5\r?\n(.*\r?\n)*?// LoadDotNet: Ops/s [\d,]+, p50 .*, Errors [\d,]+", run.Log);

    [Fact]
    public void A_setting_that_is_not_a_number_is_reported_and_the_rest_of_the_run_goes_on()
    {
        var report = run.Load("NotANumber");

        Assert.False(report.Success);
        Assert.Contains("has a [LoadTest] setting out of range: MaxP99Milliseconds must be 0 (no limit) or from 0.0001 to 86,400,000.", run.Log, StringComparison.Ordinal);
        Assert.Contains("has a [LoadTest] setting out of range: MaxP90Milliseconds must be 0 (no limit) or from 0.0001 to 86,400,000.", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void Analyzing_launch_variance_is_rejected_because_a_load_job_runs_in_one_process()
    {
        var report = run.Load("InSeveralProcesses");

        Assert.False(report.Success);
        Assert.Contains("runs in more than one process (--launchCount, [ProcessCount] or launch-variance analysis); a load job runs in one.", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_global_cleanup_that_throws_is_reported_not_left_to_crash_the_benchmark_process() =>
        Assert.Contains("LoadDotNet: [GlobalCleanup] threw InvalidOperationException: Cleanup failed.", run.Log, StringComparison.Ordinal);

    [Fact]
    public void Allowed_failed_calls_keep_the_case_passing() =>
        Assert.True(run.Load("Call").Success);

    [Fact]
    public void An_allowed_abandoned_worker_keeps_the_case_passing_and_is_logged()
    {
        var report = run.Load("HangsOnceAllowed");

        Assert.True(report.Success, run.Log);
        Assert.Contains("1 worker was still inside a call when the measured phase's drain timeout ran out; its calls are left out (AllowAbandonedWorkers = true).", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_setting_out_of_range_is_reported_before_the_run_and_the_case_fails()
    {
        var report = run.Load("NeverMeasured");

        Assert.False(report.Success);
        Assert.Contains("has a [LoadTest] setting out of range: DurationSeconds must be from 0.001 to 86,400 (one day).", run.Log, StringComparison.Ordinal);
        Assert.Contains("LoadDotNet: DurationSeconds must be from 0.001 to 86,400 (one day).", run.Log, StringComparison.Ordinal);
        Assert.DoesNotContain("[GlobalSetup] ran for a profile that cannot run.", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_with_a_failed_case_exits_with_1() =>
        Assert.Equal(1, LoadTests.ExitCode(run.Summary));

    [Fact]
    public void A_run_where_every_case_passes_exits_with_0()
    {
        var passing = SeparateRun.Of(typeof(StaysWithinItsLimits));

        Assert.True(passing.Summary.Reports.Single().Success, passing.Log);
        Assert.Equal(0, LoadTests.ExitCode([passing.Summary]));
    }

    [Fact]
    public void A_profiler_that_needs_an_extra_run_stops_the_run_with_a_reason()
    {
        var profiled = SeparateRun.Of(typeof(ProfiledUnderLoad));

        Assert.True(profiled.Summary.HasCriticalValidationErrors, profiled.Log);
        Assert.Contains("uses EventPipeProfiler, which needs an extra run of the benchmark; load jobs do not support that.", profiled.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_profiles_with_one_name_and_different_settings_stop_the_run_and_exit_with_1()
    {
        var clash = SeparateRun.Of(typeof(SameNameTwice));

        Assert.True(clash.Summary.HasCriticalValidationErrors, clash.Log);
        Assert.Contains("has [LoadTest] profiles named Load-Smoke with different settings (Workers=1, DurationSeconds=0.1, WarmupSeconds=0; Workers=2, DurationSeconds=0.1, WarmupSeconds=0); give each one its own Name.", clash.Log, StringComparison.Ordinal);
        Assert.Equal(1, LoadTests.ExitCode(clash.Summary));
    }
}
