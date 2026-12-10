namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A mix of an instance user type and a static one.</summary>
[LoadMix(Workers = 2, DurationSeconds = 0.3, WarmupSeconds = 0)]
public class HasAStaticUser
{
    [User]
    public async Task Reads() => await Load.Step("page", async () => await Task.Yield());

    [User]
    public static async Task Searches() => await Load.Step("search", async () => await Task.Yield());
}
