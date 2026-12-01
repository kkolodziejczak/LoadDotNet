using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>
/// Method shapes the load engine must call exactly as BenchmarkDotNet would. Each method throws when it was not set
/// up as BenchmarkDotNet promises, so a wrong binding shows up as errors.
/// </summary>
[LoadTest(Workers = 2, DurationSeconds = 1, WarmupSeconds = 0.2)]
public class BenchmarkShapes
{
    private int[] _data = [];

    [Params(3)]
    public int Size { get; set; }

    [GlobalSetup]
    public void Setup() => _data = new int[Size];

    [Benchmark]
    public int UsesParamsAndSetup() => _data.Length == 3 ? _data.Length : throw new InvalidOperationException("[Params] or [GlobalSetup] did not run.");

    [Benchmark]
    [Arguments(7)]
    public int TakesArguments(int value) => value == 7 ? value : throw new InvalidOperationException($"[Arguments] gave {value}.");

    [Benchmark]
    [Arguments(new byte[] { 1, 2, 3 })]
    public int TakesASpan(ReadOnlySpan<byte> bytes) => bytes.Length == 3 ? bytes[2] : throw new InvalidOperationException($"The span has {bytes.Length} bytes.");

    [Benchmark]
    public async Task<int> AwaitsTask()
    {
        await Task.Yield();
        return _data.Length;
    }

    [Benchmark]
    public ValueTask CompletesSynchronously() => ValueTask.CompletedTask;
}
