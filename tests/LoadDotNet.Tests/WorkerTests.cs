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

    [Theory]
    [InlineData("HasAStaticWorkerSetup", "CallsWithAStaticSetup")]
    [InlineData("HasAPrivateWorkerSetup", "CallsWithAPrivateSetup")]
    [InlineData("HasAGenericWorkerSetup", "CallsWithAGenericSetup")]
    [InlineData("HasAWorkerSetupThatReturnsAValue", "CallsWithASetupThatReturnsAValue")]
    public void A_setup_method_of_any_shape_a_worker_cannot_call_is_rejected(string type, string method)
    {
        var report = run.Load(method);

        Assert.False(report.Success);
        Assert.Matches($@"LoadDotNet: {type}\.{method}: .* has a \[WorkerSetup\] method, LogIn, that cannot run", run.Log);
    }

    [Fact]
    public void A_class_with_two_setup_methods_is_rejected()
    {
        var report = run.Load("CallsWithTwoSetups");

        Assert.False(report.Success);
        Assert.Matches(@"LoadDotNet: HasTwoWorkerSetups\.CallsWithTwoSetups: .* has more than one \[WorkerSetup\] method \((LogIn, LoadCart|LoadCart, LogIn)\)", run.Log);
    }

    [Fact]
    public void Setting_up_a_worker_is_never_timed()
    {
        var report = run.Load("CallsAfterASlowLogin");

        Assert.True(report.Success, run.Log); // a 300 ms login, a 100 ms limit on p99
        Assert.Contains("// SlowToSetUp: a worker logged in.", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void The_values_workers_kept_are_disposed_when_the_case_fails_too()
    {
        var report = run.Load("RefusedAfterLogIn");

        Assert.False(report.Success);
        Assert.Contains("// FailsAfterSetUp: [GlobalCleanup] found 2 of 2 sessions disposed.", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_case_with_a_stuck_worker_still_shows_why_the_other_calls_failed()
    {
        var report = run.Load("FailsBesideAStuckWorker");

        Assert.False(report.Success);
        Assert.Matches(@"// LoadDotNet: errors: [\d,]+ × InvalidOperationException: Busy \| retry\.", run.Log);
        Assert.Matches(@"^[\d,]+ × InvalidOperationException: Busy ¦ retry\.$", run.TopError("FailsBesideAStuckWorker"));
    }

    [Fact]
    public void No_value_is_disposed_once_a_worker_was_abandoned_since_its_call_may_still_use_it()
    {
        Assert.Contains("// LoadDotNet: no WorkerLocal value is disposed: a worker may still be inside a call that uses them.", run.Log, StringComparison.Ordinal);
        Assert.DoesNotContain("// HangsWhileOthersFail: a session was disposed.", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void No_value_is_disposed_when_the_phase_ends_with_an_exception_while_a_call_still_runs()
    {
        var report = run.Load("InterruptsWhileInACall");

        Assert.False(report.Success);
        Assert.Contains("LoadDotNet: ThreadInterruptedException", run.Log, StringComparison.Ordinal);
        Assert.DoesNotContain("// InterruptsTheEngine: a session was disposed.", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_value_that_fails_to_dispose_fails_the_case_even_when_every_call_succeeded()
    {
        var report = run.Load("SucceedsUntilDisposed");

        Assert.False(report.Success);
        Assert.Contains("LoadDotNet: disposing WorkerLocal values failed: 2 × InvalidOperationException: close failed", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_case_that_has_no_report_shows_no_top_error_rather_than_none() =>
        Assert.Equal("NA", run.TopError("NeverCalled"));

    [Theory]
    [InlineData(" ")]
    [InlineData("\u0007")]
    public void A_failure_outside_a_worker_still_needs_a_reason(string reason) =>
        Assert.Throws<ArgumentException>(() => Load.Fail(reason));

    [Fact]
    public void A_worker_local_value_is_only_there_inside_a_load_job()
    {
        var local = new WorkerLocal<int>();

        var thrown = Assert.Throws<InvalidOperationException>(() => local.Value);

        Assert.Contains("only there for a load job's workers", thrown.Message, StringComparison.Ordinal);
    }
}
