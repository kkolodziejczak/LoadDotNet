using System.Globalization;
using LoadDotNet.Tests.Benchmarks;

namespace LoadDotNet.Tests;

/// <summary>What a user sees of a [LoadMix] class and of steps.</summary>
public class MixTests(BenchmarkRun run)
{
    [Fact]
    public void A_mix_runs_as_one_case_shown_as_Mix()
    {
        var report = run.Mix("VisitsAShop");

        Assert.True(report.Success, run.Log);
        Assert.Equal("Mix", report.BenchmarkCase.Descriptor.WorkloadMethodDisplayInfo);
        Assert.Single(run.Summary.BenchmarksCases, benchmarkCase => benchmarkCase.Descriptor.Type.Name == "VisitsAShop");
    }

    [Fact]
    public void Each_user_type_comes_by_its_share_and_its_visits_take_their_steps()
    {
        var steps = Steps("VisitsAShop.Mix");

        var (reads, buys) = (Count(steps, "Reads", "(visit)"), Count(steps, "Buys", "(visit)"));
        Assert.InRange(reads / (double)(reads + buys), 0.65, 0.85);
        Assert.Equal(2 * reads, Count(steps, "Reads", "page"));
        Assert.Equal(buys, Count(steps, "Buys", "page"));
    }

    [Fact]
    public void A_step_that_fails_counts_as_an_error_of_its_step_and_of_its_visit()
    {
        var steps = Steps("VisitsAShop.Mix");

        var pay = Row(steps, "Buys", "pay");
        Assert.Equal(pay[5], pay[6]);
        Assert.Equal(Row(steps, "Buys", "(visit)")[5], Row(steps, "Buys", "(visit)")[6]);
        Assert.Equal("0", Row(steps, "Buys", "page")[6]);
        Assert.Equal("", pay[7]);
    }

    [Fact]
    public void The_steps_table_follows_the_summary_with_a_row_per_user_type_and_step()
    {
        Assert.Matches(@"// \* LoadDotNet steps: VisitsAShop\.Mix: Mix-4w-0\.5s-0\.2s-warmup \*", run.Log);
        Assert.Matches(@"\| Reads +\| \(visit\) +\| +[\d,]+ \| +- \|", run.Log);
        Assert.Matches(@"\| Buys +\| pay +\| +([\d,]+) \| +\1 \| +NA \| +NA \| +NA \|", run.Log);
    }

    [Fact]
    public void Each_case_logs_its_steps_table_as_its_measured_phase_ends() =>
        Assert.Matches(@"// LoadDotNet: steps:\r?\n// \| User +\| Step +\| +Count \| +Errors \|", run.Log);

    [Fact]
    public void A_load_test_that_is_not_a_mix_shows_its_steps_without_a_user()
    {
        var steps = Steps("TakesSteps.LogsInThenReads");

        Assert.Equal([("", "log in"), ("", "read")], steps.Select(row => (row[3], row[4])));
        Assert.Equal(Count(steps, "", "log in"), Count(steps, "", "read"));
        Assert.Matches(@"// \* LoadDotNet steps: TakesSteps\.LogsInThenReads: Load-2w-0\.3s-0s-warmup \*\r?\n\| Step +\| +Count \|", run.Log);
    }

    [Theory]
    [InlineData(nameof(HasAUserOutsideAMix))]
    [InlineData(nameof(HasALoneUser))]
    public void A_user_method_outside_a_mix_never_runs_alone_and_its_one_case_fails_with_the_reason(string type)
    {
        var report = Assert.Single(run.Summary.Reports, report => report.BenchmarkCase.Descriptor.Type.Name == type);

        Assert.Equal(("Mix", "NotInAMix"), (report.BenchmarkCase.Descriptor.WorkloadMethodDisplayInfo, report.BenchmarkCase.Job.ResolvedId));
        Assert.False(report.Success);
        Assert.Contains("this benchmark has [User] methods, which run only in a class with [LoadMix].", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mix_has_no_case_for_the_profile_its_user_methods_bring() =>
        Assert.DoesNotContain(run.Summary.BenchmarksCases, benchmarkCase => benchmarkCase.Job.ResolvedId == "NotInAMix" && benchmarkCase.Descriptor.Type.Name == "VisitsAShop");

    [Fact]
    public void A_user_type_that_counts_several_operations_per_visit_is_rejected_and_the_mix_fails()
    {
        var report = run.Mix(nameof(CountsOperationsInAVisit));

        Assert.False(report.Success);
        Assert.Contains("has a [User] method, ReadsTenPages, with OperationsPerInvoke = 10; a visit counts as one operation.", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mix_profile_named_like_the_one_user_methods_bring_still_runs()
    {
        var report = Assert.Single(run.Summary.Reports, report => report.BenchmarkCase.Descriptor.Type.Name == nameof(NamesItsMixNotInAMix));

        Assert.True(report.Success, run.Log);
    }

    [Fact]
    public void A_static_user_type_takes_its_share_of_the_visits()
    {
        var steps = Steps("HasAStaticUser.Mix");

        Assert.True(Count(steps, "Searches", "(visit)") > 0);
        Assert.Equal(Count(steps, "Searches", "(visit)"), Count(steps, "Searches", "search"));
        Assert.True(Count(steps, "Reads", "(visit)") > 0);
    }

    [Fact]
    public void A_user_type_that_cannot_await_its_steps_is_rejected_and_the_mix_fails()
    {
        var report = run.Mix("HasASyncUser");

        Assert.False(report.Success);
        Assert.Contains("has a [User] method, VisitsWithoutAwaiting, that returns Void; a visit returns Task or ValueTask", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mix_without_a_user_type_is_rejected_and_fails()
    {
        var report = run.Mix("HasNoUser");

        Assert.False(report.Success);
        Assert.Contains("has [LoadMix] but no [User] method to run.", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_setup_for_one_user_type_of_a_mix_is_rejected_and_the_mix_fails()
    {
        var report = run.Mix("TargetsAUserWithASetup");

        Assert.False(report.Success);
        Assert.Contains("has a [GlobalSetup] method, SetUpBuyers, that targets the [User] method Buys;", run.Log, StringComparison.Ordinal);
    }

    /// <summary>The steps file's rows of one case, each split into its fields.</summary>
    private string[][] Steps(string caseName)
    {
        var lines = run.StepsFile();
        Assert.Equal("Case,Job,Parameters,User,Step,Count,Errors,P50 (ns),P90 (ns),P99 (ns)", lines[0]);
        var rows = lines.Skip(1).Select(line => line.Split(',')).Where(row => row[0] == caseName).ToArray();
        Assert.NotEmpty(rows);
        return rows;
    }

    private static string[] Row(string[][] steps, string user, string step) => steps.Single(row => row[3] == user && row[4] == step);

    private static long Count(string[][] steps, string user, string step) => long.Parse(Row(steps, user, step)[5], CultureInfo.InvariantCulture);
}
