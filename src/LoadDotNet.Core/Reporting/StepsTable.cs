using System.Globalization;
using LoadDotNet.Core.Shared;

namespace LoadDotNet.Core.Reporting;

/// <summary>The steps of a report as a Markdown table for a log, its columns lined up.</summary>
public static class StepsTable
{
    /// <summary>
    /// The table's lines: a header, a separator and a row per step. A mix has a User column, and its rows for whole
    /// visits read "(visit)" as their step. Zero errors read "-", percentiles of rows where nothing succeeded "NA".
    /// Empty when the report has no steps.
    /// </summary>
    /// <param name="steps">The rows, as <see cref="LoadReport.Steps"/> holds them.</param>
    public static IReadOnlyList<string> Lines(IReadOnlyList<StepReport> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (steps.Count == 0) return [];
        // A report's rows are all of a mix, each with its user type, or all of a workload that is not one.
        var mix = steps[0].User is not null;
        string[][] rows = [[.. mix ? ["User"] : Array.Empty<string>(), "Step", "Count", "Errors", "p50", "p90", "p99"], .. steps.Select(Cells)];
        var widths = Enumerable.Range(0, rows[0].Length).Select(column => rows.Max(row => row[column].Length)).ToArray();
        var textColumns = mix ? 2 : 1;
        var separator = widths.Select((width, column) => new string('-', width + 1) + (column < textColumns ? "-" : ":"));
        return [Line(rows[0], widths, textColumns), $"|{string.Join("|", separator)}|", .. rows.Skip(1).Select(row => Line(row, widths, textColumns))];
    }

    private static string[] Cells(StepReport step) =>
    [
        .. step.User is { } user ? [Cell(user)] : Array.Empty<string>(), Cell(step.Step ?? "(visit)"), Count(step.Count),
        step.Errors == 0 ? "-" : Count(step.Errors), Latency(step.P50), Latency(step.P90), Latency(step.P99),
    ];

    private static string Line(string[] cells, int[] widths, int textColumns) =>
        "| " + string.Join(" | ", cells.Select((cell, column) => column < textColumns ? cell.PadRight(widths[column]) : cell.PadLeft(widths[column]))) + " |";

    /// <summary>A name as one cell: a "|" would split it, a line break would end the row.</summary>
    private static string Cell(string text) => text.Replace('|', '¦').ReplaceLineEndings(" ");

    private static string Count(long count) => count.ToString("N0", CultureInfo.InvariantCulture);

    private static string Latency(double? nanoseconds) => nanoseconds is { } value ? Durations.Format(value) : "NA";
}
