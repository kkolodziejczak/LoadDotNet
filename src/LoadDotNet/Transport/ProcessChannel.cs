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

    /// <summary>Benchmark process: writes the report where the host asked for it.</summary>
    public static void WriteReport(LoadReport report)
    {
        if (Environment.GetEnvironmentVariable(ResultFileVariable) is { Length: > 0 } path)
            File.WriteAllText(path, report.ToJson());
    }

    /// <summary>Host: reads and deletes a report file. Never throws; a missing or unreadable file gives null.</summary>
    public static LoadReport? TakeReport(string path)
    {
        try
        {
            var json = File.Exists(path) ? File.ReadAllText(path) : null;
            File.Delete(path);
            return LoadReport.TryParse(json, out var report) ? report : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
