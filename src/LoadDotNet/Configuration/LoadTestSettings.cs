using System.Globalization;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Thresholds;

namespace LoadDotNet.Configuration;

/// <summary>
/// One load profile, as [LoadTest] sets it. The defaults here are the attribute's defaults. Values come from user
/// code unchecked: <see cref="Problems"/> lists what is wrong before anything runs.
/// </summary>
internal sealed record LoadTestSettings
{
    /// <summary>Every setting at its default; <see cref="Workers"/> resolves to one per logical processor.</summary>
    public static readonly LoadTestSettings Default = new();

    private const double MaxSeconds = 86_400;

    public int Workers { get; init; } = Environment.ProcessorCount;

    public double DurationSeconds { get; init; } = 10;

    public double WarmupSeconds { get; init; } = 2;

    public double DrainTimeoutSeconds { get; init; } = 10;

    public double RampUpSeconds { get; init; }

    public double TargetRps { get; init; }

    public int MaxQueue { get; init; }

    public double MaxP50Milliseconds { get; init; }

    public double MaxP90Milliseconds { get; init; }

    public double MaxP99Milliseconds { get; init; }

    public double MaxLatencyMilliseconds { get; init; }

    public double MinOpsPerSecond { get; init; }

    public double MaxErrorRatio { get; init; }

    public double MaxDroppedRatio { get; init; }

    public bool AllowAbandonedWorkers { get; init; }

    /// <summary>
    /// "Load-16w", or "Load-2000rps-16w" for the open model, plus every timing setting that differs from its default:
    /// "Load-16w-30s".
    /// </summary>
    public string DefaultJobName() => string.Create(CultureInfo.InvariantCulture,
        $"Load-{(TargetRps > 0 ? $"{TargetRps}rps-" : "")}{Workers}w{Suffix(DurationSeconds, Default.DurationSeconds, "s")}{Suffix(WarmupSeconds, Default.WarmupSeconds, "s-warmup")}{Suffix(DrainTimeoutSeconds, Default.DrainTimeoutSeconds, "s-drain")}{Suffix(RampUpSeconds, Default.RampUpSeconds, "s-ramp")}");

    private static string Suffix(double value, double defaultValue, string unit) =>
        value == defaultValue ? "" : string.Create(CultureInfo.InvariantCulture, $"-{value}{unit}");

    /// <summary>
    /// The workers and every setting that differs from its default, as the attribute spells them:
    /// "Workers=16, DurationSeconds=30, MaxP99Milliseconds=5". Two profiles describe alike only when they run alike.
    /// </summary>
    public string Describe() => string.Join(", ", Entries()
        .Where(entry => entry.Name == nameof(Workers) || !Equals(entry.Value, entry.DefaultValue))
        .Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Name}={entry.Value}")));

    /// <summary>Why these settings cannot run, in the attribute's terms; empty when they can.</summary>
    public IEnumerable<string> Problems() => Rules().Where(rule => !rule.Holds).Select(rule => rule.Problem);

    private IEnumerable<(bool Holds, string Problem)> Rules() =>
    [
        (Workers >= 1, "Workers must be 0 (one per logical processor) or more."),
        (DurationSeconds is >= 0.001 and <= MaxSeconds, "DurationSeconds must be from 0.001 to 86,400 (one day)."),
        (WarmupSeconds is 0 or (>= 0.001 and <= MaxSeconds), "WarmupSeconds must be 0 (no warmup) or from 0.001 to 86,400 (one day)."),
        (DrainTimeoutSeconds is >= 0 and <= MaxSeconds, "DrainTimeoutSeconds must be from 0 to 86,400 (one day)."),
        (RampUpSeconds >= 0 && RampUpSeconds < DurationSeconds, "RampUpSeconds must be from 0 (no ramp-up) to less than DurationSeconds."),
        (TargetRps is >= 0 and <= ArrivalRate.MaxPerSecond, "TargetRps must be 0 (closed model: workers call back to back) or up to 10,000,000."),
        (MaxQueue >= 0, "MaxQueue must be 0 (the default queue) or more."),
        (MaxQueue == 0 || TargetRps > 0, "MaxQueue applies only to the open model: set TargetRps, or remove MaxQueue."),
        .. Limits().Select(limit => (limit.Value >= 0 && double.IsFinite(limit.Value), $"{limit.Name} must be 0 (no limit) or more.")),
        (MaxErrorRatio is >= 0 and <= 1, "MaxErrorRatio must be from 0 (no failed call allowed) to 1 (any number of failed calls)."),
        (MaxDroppedRatio is >= 0 and <= 1, "MaxDroppedRatio must be from 0 (no dropped arrival allowed) to 1 (any number of dropped arrivals)."),
    ];

    /// <summary>The limits a measured phase must stay within, each with the setting that asked for it.</summary>
    public IEnumerable<(LoadThreshold Threshold, string Setting)> Thresholds()
    {
        foreach (var (percentile, name, milliseconds) in LatencyLimits())
            if (milliseconds > 0) yield return (new LatencyLimit(percentile, TimeSpan.FromMilliseconds(milliseconds)), Setting(name, milliseconds));
        if (MinOpsPerSecond > 0) yield return (new ThroughputFloor(MinOpsPerSecond), Setting(nameof(MinOpsPerSecond), MinOpsPerSecond));
        yield return (new ErrorRatioLimit(MaxErrorRatio), Setting(nameof(MaxErrorRatio), MaxErrorRatio));
        yield return (new DroppedRatioLimit(MaxDroppedRatio), Setting(nameof(MaxDroppedRatio), MaxDroppedRatio));
    }

    private static string Setting(string name, double value) => string.Create(CultureInfo.InvariantCulture, $"{name} = {value}");

    public LoadProfile MeasuredProfile() => Profile(DurationSeconds) with { RampUp = TimeSpan.FromSeconds(RampUpSeconds) };

    /// <summary>The warmup runs at full load, without the ramp-up: it exists to get the code under test warm.</summary>
    public LoadProfile? WarmupProfile() => WarmupSeconds > 0 ? Profile(WarmupSeconds) : null;

    private LoadProfile Profile(double seconds) => new(Workers, TimeSpan.FromSeconds(seconds))
    {
        DrainTimeout = TimeSpan.FromSeconds(DrainTimeoutSeconds),
        Rate = TargetRps > 0 ? new ArrivalRate(TargetRps) { MaxQueue = MaxQueue } : null,
    };

    private (double Percentile, string Name, double Milliseconds)[] LatencyLimits() =>
    [
        (50, nameof(MaxP50Milliseconds), MaxP50Milliseconds),
        (90, nameof(MaxP90Milliseconds), MaxP90Milliseconds),
        (99, nameof(MaxP99Milliseconds), MaxP99Milliseconds),
        (100, nameof(MaxLatencyMilliseconds), MaxLatencyMilliseconds),
    ];

    private IEnumerable<(string Name, double Value)> Limits() =>
        LatencyLimits().Select(limit => (limit.Name, limit.Milliseconds)).Append((nameof(MinOpsPerSecond), MinOpsPerSecond));

    private (string Name, object Value, object DefaultValue)[] Entries() =>
    [
        (nameof(Workers), Workers, Default.Workers),
        (nameof(TargetRps), TargetRps, Default.TargetRps),
        (nameof(MaxQueue), MaxQueue, Default.MaxQueue),
        (nameof(DurationSeconds), DurationSeconds, Default.DurationSeconds),
        (nameof(WarmupSeconds), WarmupSeconds, Default.WarmupSeconds),
        (nameof(DrainTimeoutSeconds), DrainTimeoutSeconds, Default.DrainTimeoutSeconds),
        (nameof(RampUpSeconds), RampUpSeconds, Default.RampUpSeconds),
        (nameof(MaxP50Milliseconds), MaxP50Milliseconds, Default.MaxP50Milliseconds),
        (nameof(MaxP90Milliseconds), MaxP90Milliseconds, Default.MaxP90Milliseconds),
        (nameof(MaxP99Milliseconds), MaxP99Milliseconds, Default.MaxP99Milliseconds),
        (nameof(MaxLatencyMilliseconds), MaxLatencyMilliseconds, Default.MaxLatencyMilliseconds),
        (nameof(MinOpsPerSecond), MinOpsPerSecond, Default.MinOpsPerSecond),
        (nameof(MaxErrorRatio), MaxErrorRatio, Default.MaxErrorRatio),
        (nameof(MaxDroppedRatio), MaxDroppedRatio, Default.MaxDroppedRatio),
        (nameof(AllowAbandonedWorkers), AllowAbandonedWorkers, Default.AllowAbandonedWorkers),
    ];
}
