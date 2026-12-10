using LoadDotNet.Spike;

namespace LoadDotNet.Samples;

// SPIKE: two user types in one case. "page" takes 10 ms, "search" 30 ms; pauses are 50-100 ms and must not be timed.
[LoadMix]
[LoadTest(Workers = 16, DurationSeconds = 3, WarmupSeconds = 0.5)]
public class ShopVisitors
{
    [User("Visitors", Share = 3)]
    public async Task ReadsThenComesBack()
    {
        await Load.Step("page", () => Task.Delay(10));
        await Load.Pause(0.05, 0.1);
        await Load.Step("page", () => Task.Delay(10));
    }

    [User("Visitors", Share = 1)]
    public async Task Searches()
    {
        await Load.Step("search", () => Task.Delay(30));
        await Load.Step("page", () => Task.Delay(10));
    }
}
