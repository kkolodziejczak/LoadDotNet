namespace LoadDotNet.Tests;

/// <summary>What a user sees when the workers of a load job keep their own state.</summary>
public class WorkerTests(BenchmarkRun run)
{
    [Fact]
    public void Each_worker_is_set_up_once_and_keeps_its_own_state_through_both_phases()
    {
        var report = run.Load("UsesItsOwnSession");

        Assert.True(report.Success, run.Log);
        Assert.Equal(0, report.Metrics["LoadDotNet.Errors"].Value);
    }

    [Fact]
    public void The_values_workers_kept_are_disposed_before_global_cleanup() =>
        Assert.Contains("// KeepsStatePerWorker: [GlobalCleanup] found all 3 sessions disposed.", run.Log, StringComparison.Ordinal);

    [Fact]
    public void A_summary_exported_again_after_the_run_still_shows_why_calls_failed()
    {
        var logger = new BenchmarkDotNet.Loggers.AccumulationLogger();

        BenchmarkDotNet.Exporters.Csv.CsvExporter.Default.ExportToLog(run.Summary, logger);

        Assert.Contains("× InvalidOperationException: Planned failure.", logger.GetLog(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_setup_that_fails_fails_the_case_and_says_why()
    {
        var report = run.Load("NeverCalled");

        Assert.False(report.Success);
        Assert.Contains("LoadDotNet: [WorkerSetup] failed, so the case has no result: 2 × InvalidOperationException: Login refused.", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_setup_method_no_worker_can_call_is_rejected_before_the_run_and_the_case_fails()
    {
        var report = run.Load("CallsWithABrokenSetup");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: HasABrokenWorkerSetup\.CallsWithABrokenSetup: .* has a \[WorkerSetup\] method, LogIn, that cannot run", run.Log);
        Assert.Contains("LoadDotNet: this benchmark has a [WorkerSetup] method, LogIn, that cannot run", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void An_async_void_setup_is_rejected_because_it_cannot_be_waited_for()
    {
        var report = run.Load("CallsAfterAnAsyncVoidSetup");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: HasAnAsyncVoidWorkerSetup\.CallsAfterAnAsyncVoidSetup: .* has a \[WorkerSetup\] method, LogIn, that cannot run: .*not async void", run.Log);
    }

    [Fact]
    public void An_async_void_override_of_a_setup_is_rejected_too()
    {
        var report = run.Load("CallsAfterAnAsyncVoidOverride");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: OverridesItsSetupWithAsyncVoid\.CallsAfterAnAsyncVoidOverride: .* has a \[WorkerSetup\] method, LogIn, that cannot run: .*not async void", run.Log);
    }

    [Fact]
    public void A_worker_local_value_is_only_there_inside_a_load_job()
    {
        var local = new WorkerLocal<int>();

        var thrown = Assert.Throws<InvalidOperationException>(() => local.Value);

        Assert.Contains("only there for a load job's workers", thrown.Message, StringComparison.Ordinal);
    }
}
