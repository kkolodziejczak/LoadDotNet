using System.Globalization;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Configuration;

/// <summary>One load profile, as [LoadTest] sets it.</summary>
internal sealed record LoadTestSettings(int Workers, double DurationSeconds, double WarmupSeconds, double DrainTimeoutSeconds)
{
    /// <summary>"Load-16w", plus every setting that differs from its default: "Load-16w-30s".</summary>
    public string DefaultJobName() => string.Create(CultureInfo.InvariantCulture,
        $"Load-{Workers}w{Suffix(DurationSeconds, 10, "s")}{Suffix(WarmupSeconds, 2, "s-warmup")}{Suffix(DrainTimeoutSeconds, 10, "s-drain")}");

    public LoadProfile MeasuredProfile() => Profile(DurationSeconds);

    public LoadProfile? WarmupProfile() => WarmupSeconds > 0 ? Profile(WarmupSeconds) : null;

    private static string Suffix(double value, double defaultValue, string unit) =>
        value == defaultValue ? "" : string.Create(CultureInfo.InvariantCulture, $"-{value}{unit}");

    private LoadProfile Profile(double seconds) =>
        new(Workers, TimeSpan.FromSeconds(seconds)) { DrainTimeout = TimeSpan.FromSeconds(DrainTimeoutSeconds) };
}
