using System.Globalization;

namespace LoadDotNet.Core.Shared;

/// <summary>Durations as people read them: "850 µs", "12.4 ms".</summary>
internal static class Durations
{
    public static string Format(double nanoseconds) => nanoseconds switch
    {
        >= 1e6 => string.Create(CultureInfo.InvariantCulture, $"{nanoseconds / 1e6:#,0.###} ms"),
        >= 1e3 => string.Create(CultureInfo.InvariantCulture, $"{nanoseconds / 1e3:#,0.###} µs"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{nanoseconds:#,0} ns"),
    };
}
