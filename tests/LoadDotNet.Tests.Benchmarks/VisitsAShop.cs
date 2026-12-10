using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Tests.Benchmarks;

/// <summary>
/// A mix of two user types: readers, three for each buyer, read two pages with a pause between; buyers read a page
/// and pay, and every payment is declined. Its other [Benchmark] method must not run in the mix.
/// </summary>
[LoadMix(Workers = 4, DurationSeconds = 0.5, WarmupSeconds = 0.2, MaxErrorRatio = 1)]
public class VisitsAShop
{
    [User(Share = 3)]
    public async Task Reads()
    {
        await Load.Step("page", Answer);
        await Load.Pause(0.001, 0.002);
        await Load.Step("page", Answer);
    }

    [User]
    public async Task Buys()
    {
        await Load.Step("page", Answer);
        await Load.Step("pay", () =>
        {
            Load.Fail("Card declined.");
            return Answer();
        });
    }

    [Benchmark]
    public void NotInTheMix() => throw new InvalidOperationException("A [Benchmark] method ran in a mix.");

    private static async Task Answer() => await Task.Yield();
}
