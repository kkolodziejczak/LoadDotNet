using BenchmarkDotNet.Reports;

namespace LoadDotNet.Tests;

/// <summary>What a user sees of [LoadTest(Shape = nameof(...))]: load over time from a member of the class.</summary>
public class ShapeTests(BenchmarkRun run)
{
    [Fact]
    public void A_load_test_follows_the_shape_its_Shape_member_gives_and_is_named_after_it()
    {
        var report = Report("FollowsAShape", "Load-UpHoldDown-0s-warmup");

        Assert.True(report.Success, run.Log);
        Assert.Contains("// LoadDotNet: Shape=UpHoldDown, WarmupSeconds=0", run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rate_shape_can_come_from_an_instance_method_and_uses_the_workers_set_beside_it()
    {
        var report = Report("ArrivesInWaves", "Load-Waves-4w-0.1s-warmup");

        Assert.True(report.Success, run.Log);
        Assert.Contains("// LoadDotNet: Shape=Waves, Workers=4, WarmupSeconds=0.1", run.Log, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Load-Missing-0s-warmup", "has Shape = \"Missing\", but no public property, field or method Missing without parameters.")]
    [InlineData("Load-NotAShape-0s-warmup", "has Shape = \"NotAShape\", but NotAShape gives Int32, not LoadShape.")]
    [InlineData("Load-Ramp-3w-0s-warmup", "has Shape = \"Ramp\", a worker shape, and Workers = 3: the shape sets the workers, so remove Workers.")]
    [InlineData("Load-Ramp-0s-warmup", "Shape sets the load over time: remove DurationSeconds, RampUpSeconds and TargetRps.")]
    [InlineData("Load-Endless-0s-warmup", "has Shape = \"Endless\", but reading Endless threw ArgumentOutOfRangeException: A shape lasts at most TimeSpan.MaxValue in all.")]
    [InlineData("Load-Crowd-500s-warmup", "has Shape = \"Crowd\" with 100,000 workers over 500 seconds: each worker keeps 24 bytes per second of a phase")]
    public void A_shape_that_cannot_run_is_rejected_and_its_case_fails(string job, string problem)
    {
        var report = Report("HasBadShapes", job);

        Assert.False(report.Success);
        Assert.Contains(problem, run.Log, StringComparison.Ordinal);
    }

    [Fact]
    public void A_shape_is_checked_with_the_case_s_params_set_as_it_runs_with_them()
    {
        var report = Report("RampsToItsParams", "Load-Ramp-0s-warmup");

        Assert.True(report.Success, run.Log);
        Assert.DoesNotContain("has Shape = \"Ramp\", a worker shape that never has a worker.", run.Log, StringComparison.Ordinal);
    }

    private BenchmarkReport Report(string type, string job) =>
        run.Summary.Reports.SingleOrDefault(report => report.BenchmarkCase.Descriptor.Type.Name == type && report.BenchmarkCase.Job.ResolvedId == job)
        ?? throw new InvalidOperationException($"No report for {type} under {job}. BenchmarkDotNet output:{Environment.NewLine}{run.Log}");
}
