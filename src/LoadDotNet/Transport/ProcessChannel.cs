using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using LoadDotNet.Configuration;
using LoadDotNet.Core.Reporting;

namespace LoadDotNet.Transport;

/// <summary>
/// How a load case talks across BenchmarkDotNet 0.15's process boundary, which has no channel for diagnosers: the
/// host puts the settings and the path of a private result file into the benchmark process's environment; the
/// engine reads the settings and writes its report to that file; the host reads the file back.
/// </summary>
internal static class ProcessChannel
{
    private const string SettingsVariable = "LOADDOTNET_SETTINGS";
    private const string ResultFileVariable = "LOADDOTNET_RESULT_FILE";

    /// <summary>
    /// A setting can be NaN or infinite: validation reports it, but the case's process still starts, and it must get
    /// the settings to fail with that same message instead of the host crashing here.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    /// <summary>Host: prepares a benchmark process that has not started yet. Returns the path its report will be written to.</summary>
    public static string Open(ProcessStartInfo process, LoadTestSettings settings)
    {
        var resultFile = Path.Combine(Path.GetTempPath(), $"loaddotnet-{Guid.NewGuid():N}.json");
        process.Environment[SettingsVariable] = JsonSerializer.Serialize(settings, Json);
        process.Environment[ResultFileVariable] = resultFile;
        return resultFile;
    }

    /// <summary>Benchmark process: the settings the host handed over. Never throws.</summary>
    public static bool TryReadSettings([NotNullWhen(true)] out LoadTestSettings? settings, out string problem)
    {
        settings = null;
        var json = Environment.GetEnvironmentVariable(SettingsVariable);
        problem = $"{SettingsVariable} is not set: the job was not created by [LoadTest], or it ran in-process or in more than one launch.";
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            settings = JsonSerializer.Deserialize<LoadTestSettings>(json, Json);
            problem = $"{SettingsVariable} is empty.";
            return settings is not null;
        }
        catch (JsonException exception)
        {
            problem = $"{SettingsVariable} is unreadable: {exception.Message}";
            return false;
        }
    }

    /// <summary>Benchmark process: writes the report where the host asked for it. False, and why, when it cannot.</summary>
    public static bool TryWriteReport(LoadReport report, [NotNullWhen(false)] out string? problem)
    {
        if (Environment.GetEnvironmentVariable(ResultFileVariable) is not { Length: > 0 } path)
        {
            problem = $"the report has nowhere to go: {ResultFileVariable} is not set.";
            return false;
        }
        problem = null;
        try
        {
            File.WriteAllText(path, report.ToJson());
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            problem = $"the report could not be written to {path}: {exception.Message}";
            return false;
        }
    }

    /// <summary>
    /// Host: reads and deletes a report file. Never throws. Null when there is none, as when the case failed before it
    /// measured, and when it cannot be read; then <paramref name="problem"/> says why.
    /// </summary>
    public static LoadReport? TakeReport(string path, out string? problem)
    {
        if (ReadAndDelete(path, out problem) is not { } json) return null;
        if (LoadReport.TryParse(json, out var report)) return report;
        problem = json.Length == 0
            ? "its report could not be read: the file is empty."
            : $"its report could not be read: it is cut short, or not a version {LoadReport.CurrentVersion} LoadDotNet report.";
        return null;
    }

    /// <summary>
    /// The text of a report file, which it then deletes; null when there is none, or it cannot be read. A file that
    /// cannot be deleted is left in the temp folder, and its text is still used.
    /// </summary>
    private static string? ReadAndDelete(string path, out string? problem)
    {
        problem = null;
        if (!File.Exists(path)) return null;
        try
        {
            var json = File.ReadAllText(path);
            DeleteIfPossible(path);
            return json;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = $"its report could not be read: {exception.Message}";
            return null;
        }
    }

    private static void DeleteIfPossible(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Only a temp file is left behind.
        }
    }
}
