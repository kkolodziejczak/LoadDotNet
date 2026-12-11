using System.Globalization;

namespace LoadDotNet.Tests;

/// <summary>The timeline file: each second of each load case's measured window, next to BenchmarkDotNet's reports.</summary>
public class TimelineTests(BenchmarkRun run)
{
    [Fact]
    public void Each_second_of_the_window_gets_a_row_with_its_own_mean_latency()
    {
        // Calls take 0.1 ms in the first second and 10 ms in the second.
        var rows = Timeline("ChangingLatency.FastThenSlow");

        Assert.Equal(["0", "1"], rows.Select(row => row[3]));
        Assert.InRange(Number(rows[0][6]), 50_000, 1_000_000);
        Assert.InRange(Number(rows[1][6]), 2_000_000, 50_000_000);
    }

    [Fact]
    public void A_second_counts_its_calls_and_the_ones_that_failed()
    {
        // Every second call fails, counted across the warmup too, so the window's errors are half its calls, give or take one.
        var rows = Timeline("FailsEveryOtherCall.Call");

        var (calls, errors) = (rows.Sum(row => Number(row[4])), rows.Sum(row => Number(row[5])));
        Assert.True(calls > 0, "The case made no call.");
        Assert.InRange(errors * 2, calls - 2, calls + 2);
    }

    [Fact]
    public void A_micro_benchmark_has_no_timeline()
    {
        // MicroAndLoad's method runs under its class's micro job and under a load job; only the load job is timed per second.
        var jobs = run.TimelineFile().Skip(1).Select(line => line.Split(',')).Where(row => row[0].StartsWith("MicroAndLoad.", StringComparison.Ordinal))
            .Select(row => row[1]).Distinct();

        Assert.Equal(run.Load("Sum").BenchmarkCase.Job.ResolvedId, Assert.Single(jobs));
    }

    /// <summary>The timeline file's rows of one case, each split into its fields.</summary>
    private string[][] Timeline(string caseName)
    {
        var lines = run.TimelineFile();
        Assert.Equal("Case,Job,Parameters,Second,Calls,Errors,Mean (ns)", lines[0]);
        var rows = lines.Skip(1).Select(line => line.Split(',')).Where(row => row[0] == caseName).ToArray();
        Assert.NotEmpty(rows);
        return rows;
    }

    private static double Number(string field) => double.Parse(field, CultureInfo.InvariantCulture);
}
