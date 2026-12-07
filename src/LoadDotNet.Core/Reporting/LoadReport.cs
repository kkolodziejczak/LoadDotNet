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
    /// <summary>The format version this build writes. Version 2 added <see cref="ErrorReasons"/>.</summary>
    public const int CurrentVersion = 2;

    /// <summary>How many reasons for errors a report keeps.</summary>
    public const int MaxErrorReasons = 5;

    /// <summary>The most common reasons for errors, most common first; at most <see cref="MaxErrorReasons"/>.</summary>
    public IReadOnlyList<ErrorCount> ErrorReasons { get; init; } = [];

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
        };
    }

    /// <summary>
    /// One line for a log: each metric this build knows, in report order, with its unit ("p99 1.2 ms").
    /// </summary>
    public string Describe() => string.Join(", ", LoadMetrics.All
        .Where(definition => Metrics.ContainsKey(definition.Id))
        .Select(definition => $"{definition.DisplayName} {Format(Metrics[definition.Id], definition.Unit)}"));

    /// <summary>
    /// One line for a log: why calls failed, the most common reason first, with the errors not listed summed up
    /// ("2,500 × TimeoutException: too slow; 12 × other reasons"). Null when no call failed.
    /// </summary>
    public string? DescribeErrors()
    {
        var errors = Metrics.TryGetValue(LoadMetrics.ErrorsId, out var count) ? (long)count : 0;
        if (errors == 0) return null;
        var unlisted = errors - ErrorReasons.Sum(reason => reason.Count);
        return string.Join("; ", unlisted > 0 ? [.. ErrorReasons, new ErrorCount("other reasons", unlisted)] : ErrorReasons);
    }

    private static string Format(double value, MetricUnit unit) =>
        unit == MetricUnit.Nanoseconds ? Durations.Format(value) : value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The report as JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>Reads a report written by <see cref="ToJson"/>. Never throws: anything unreadable returns false.</summary>
    public static bool TryParse(string? json, [NotNullWhen(true)] out LoadReport? report)
    {
        report = null;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            var parsed = JsonSerializer.Deserialize<LoadReport>(json);
            if (parsed?.Metrics is null) return false;
            // A version 1 report has no reasons; a null list reads the same.
            report = parsed with { ErrorReasons = parsed.ErrorReasons ?? [] };
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
