using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Core.Tests.Reporting;

public class StepsTableTests
{
    [Fact]
    public void A_mix_shows_a_row_per_user_types_visits_and_per_step_with_its_columns_lined_up()
    {
        var lines = StepsTable.Lines(
        [
            new StepReport("ReadsThenComesBack", null, 381, 0, 108e6, 128e6, 140e6),
            new StepReport("ReadsThenComesBack", "page", 762, 0, 15.4e6, 17.9e6, 19.6e6),
            new StepReport("Searches", "search", 1_220, 3, 30_800, 33_100, 35_400),
        ]);

        Assert.Equal(
        [
            "| User               | Step    | Count | Errors |     p50 |     p90 |     p99 |",
            "|--------------------|---------|------:|-------:|--------:|--------:|--------:|",
            "| ReadsThenComesBack | (visit) |   381 |      - |  108 ms |  128 ms |  140 ms |",
            "| ReadsThenComesBack | page    |   762 |      - | 15.4 ms | 17.9 ms | 19.6 ms |",
            "| Searches           | search  | 1,220 |      3 | 30.8 µs | 33.1 µs | 35.4 µs |",
        ], lines);
    }

    [Fact]
    public void Steps_of_a_workload_that_is_not_a_mix_have_no_user_column()
    {
        var lines = StepsTable.Lines([new StepReport(null, "page", 10, 0, 1_000, 1_000, 1_000)]);

        Assert.Equal(
        [
            "| Step | Count | Errors |  p50 |  p90 |  p99 |",
            "|------|------:|-------:|-----:|-----:|-----:|",
            "| page |    10 |      - | 1 µs | 1 µs | 1 µs |",
        ], lines);
    }

    [Fact]
    public void A_step_where_nothing_succeeded_has_no_percentiles()
    {
        var row = StepsTable.Lines([new StepReport(null, "pay", 4, 4, null, null, null)])[2];

        Assert.Equal("| pay  |     4 |      4 |  NA |  NA |  NA |", row);
    }

    [Fact]
    public void A_name_cannot_break_the_table()
    {
        var row = StepsTable.Lines([new StepReport(null, "a|b\nc", 1, 0, 1, 1, 1)])[2];

        Assert.StartsWith("| a¦b c |", row, StringComparison.Ordinal);
    }

    [Fact]
    public void A_table_needs_its_rows() =>
        Assert.Throws<ArgumentNullException>(() => StepsTable.Lines(null!));

    [Fact]
    public void A_report_without_steps_has_no_table() =>
        Assert.Empty(StepsTable.Lines([]));
}
