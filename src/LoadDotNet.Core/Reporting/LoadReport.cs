using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Shared;

namespace LoadDotNet.Core.Reporting;

/// <summary>
/// A load result as it travels from the benchmark process to the host: named numbers, so adding a metric never
/// changes the format, and the most common reasons for errors. Readers ignore metrics they do not know.
/// </summary>
/// <param name="Version">Format version; see <see cref="CurrentVersion"/>.</param>
/// <param name="Metrics">Value of each metric by <see cref="MetricDefinition.Id"/>.</param>
public sealed record LoadReport(int Version, IReadOnlyDictionary<string, double> Metrics)
{
    /// <summary>
    /// The format version this build writes. Version 2 added <see cref="ErrorReasons"/>; version 3, counts that are lower
    /// bounds (<see cref="ErrorCount.AtLeast"/>); version 4, <see cref="Steps"/>; version 5, <see cref="Timeline"/>.
    /// </summary>
    public const int CurrentVersion = 5;

    /// <summary>How many reasons for errors a report keeps.</summary>
    public const int MaxErrorReasons = 5;

    /// <summary>The most common reasons for errors, most common first; at most <see cref="MaxErrorReasons"/>.</summary>
    public IReadOnlyList<ErrorCount> ErrorReasons { get; init; } = [];

    /// <summary>The steps table: one row per step, and for a mix per user type's whole visit (see <see cref="LoadPhaseResult.Steps"/>).</summary>
    public IReadOnlyList<StepReport> Steps { get; init; } = [];

    /// <summary>Each second of the measured window, from its start (see <see cref="LoadPhaseResult.Timeline"/>).</summary>
    public IReadOnlyList<TimelineSecond> Timeline { get; init; } = [];

    /// <summary>Measures every metric of <see cref="LoadMetrics.All"/> on a phase result.</summary>
    /// <param name="result">The measured phase.</param>
    /// <param name="operationsPerInvoke">Operations one call performs; at least 1.</param>
    public static LoadReport From(LoadPhaseResult result, long operationsPerInvoke)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(operationsPerInvoke);
        return new LoadReport(CurrentVersion, new Dictionary<string, double>(LoadMetrics.Measure(result, operationsPerInvoke)))
        {
            ErrorReasons = [.. result.ErrorReasons.Take(MaxErrorReasons)],
            Steps = [.. result.Steps.Select(StepReport.From)],
            Timeline = [.. result.Timeline],
        };
    }

    /// <summary>
    /// One line for a log: each metric this build knows, in report order, with its unit ("p99 1.2 ms").
    /// </summary>
    public string Describe() => string.Join(", ", LoadMetrics.All
        .Where(definition => Metrics.ContainsKey(definition.Id))
        .Select(definition => $"{definition.DisplayName} {Format(Metrics[definition.Id], definition.Unit)}"));

    /// <summary>
    /// One line for a log: why calls failed, as <see cref="DescribeReasons"/> lays it out. Null when no call failed.
    /// </summary>
    public string? DescribeErrors()
    {
        var errors = Metrics.TryGetValue(LoadMetrics.ErrorsId, out var count) ? (long)count : 0;
        return errors == 0 ? null : DescribeReasons(ErrorReasons, errors);
    }

    /// <summary>
    /// Why <paramref name="failures"/> things failed: the first <see cref="MaxErrorReasons"/> reasons, then the rest
    /// summed up ("2,500 × TimeoutException: too slow; 12 × other reasons"). When the counts are lower bounds, the sum
    /// is an upper one ("up to 12 × other reasons").
    /// </summary>
    /// <param name="reasons">The reasons, the most common first.</param>
    /// <param name="failures">How many failed in all.</param>
    public static string DescribeReasons(IReadOnlyList<ErrorCount> reasons, long failures)
    {
        var listed = reasons.Take(MaxErrorReasons).ToArray();
        var unlisted = failures - listed.Sum(reason => reason.Count);
        if (unlisted <= 0) return string.Join("; ", listed);
        var upTo = listed.Any(reason => reason.AtLeast) ? "up to " : "";
        return string.Create(CultureInfo.InvariantCulture, $"{string.Join("; ", listed)}; {upTo}{unlisted:N0} × other reasons");
    }

    private static string Format(double value, MetricUnit unit) =>
        unit == MetricUnit.Nanoseconds ? Durations.Format(value) : value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The report as JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>
    /// Reads a report that <see cref="ToJson"/> of a build with the same <see cref="CurrentVersion"/> wrote. Never
    /// throws: a report of another version, or anything unreadable, returns false.
    /// </summary>
    public static bool TryParse(string? json, [NotNullWhen(true)] out LoadReport? report)
    {
        report = null;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            var parsed = JsonSerializer.Deserialize<LoadReport>(json);
            if (parsed is not { Version: CurrentVersion, Metrics: not null, ErrorReasons: not null, Steps: not null, Timeline: not null }
                || parsed.ErrorReasons.Any(reason => reason?.Reason is null) || parsed.Steps.Any(step => step is null)) return false;
            report = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
