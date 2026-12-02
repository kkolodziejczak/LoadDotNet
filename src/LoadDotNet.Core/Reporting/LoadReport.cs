using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Shared;

namespace LoadDotNet.Core.Reporting;

/// <summary>
/// A load result as it travels from the benchmark process to the host: named numbers, so adding a metric never
/// changes the format. Readers ignore metrics they do not know.
/// </summary>
/// <param name="Version">Format version; see <see cref="CurrentVersion"/>.</param>
/// <param name="Metrics">Value of each metric by <see cref="MetricDefinition.Id"/>.</param>
public sealed record LoadReport(int Version, IReadOnlyDictionary<string, double> Metrics)
{
    /// <summary>The format version this build writes.</summary>
    public const int CurrentVersion = 1;

    /// <summary>Measures every metric of <see cref="LoadMetrics.All"/> on a phase result.</summary>
    /// <param name="result">The measured phase.</param>
    /// <param name="operationsPerInvoke">Operations one call performs; at least 1.</param>
    public static LoadReport From(LoadPhaseResult result, long operationsPerInvoke)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(operationsPerInvoke);
        return new LoadReport(CurrentVersion, new Dictionary<string, double>(LoadMetrics.Measure(result, operationsPerInvoke)));
    }

    /// <summary>
    /// One line for a log: each metric this build knows, in report order, with its unit ("p99 1.2 ms").
    /// </summary>
    public string Describe() => string.Join(", ", LoadMetrics.All
        .Where(definition => Metrics.ContainsKey(definition.Id))
        .Select(definition => $"{definition.DisplayName} {Format(Metrics[definition.Id], definition.Unit)}"));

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
            report = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
