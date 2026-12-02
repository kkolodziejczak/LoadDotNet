using System.Collections.Concurrent;
using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Samples;

/// <summary>
/// The same method as a micro-benchmark and under load. The micro-benchmark job is the baseline, so the Ratio column
/// of the load row shows how much slower one call gets when eight callers share the dictionary.
/// </summary>
[SimpleJob(baseline: true)]
public class Lookup
{
    private readonly ConcurrentDictionary<int, string> _cache = new();

    [Params(1_000)]
    public int Keys { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        for (var key = 0; key < Keys; key++) _cache[key] = key.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    [Benchmark]
    [LoadTest(Workers = 8, DurationSeconds = 5)]
    public string? Get() => _cache.TryGetValue(Keys / 2, out var value) ? value : null;
}
