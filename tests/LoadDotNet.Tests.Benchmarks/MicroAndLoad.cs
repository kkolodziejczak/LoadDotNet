using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A method-level [LoadTest] next to the class's micro job: the method gets both rows.</summary>
[DryJob]
public class MicroAndLoad
{
    [Benchmark]
    [LoadTest(Workers = 2, DurationSeconds = 1, WarmupSeconds = 0.2)]
    public int Sum()
    {
        var sum = 0;
        for (var i = 0; i < 100; i++) sum += i;
        return sum;
    }
}
