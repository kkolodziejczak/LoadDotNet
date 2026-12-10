namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A mix whose second user type counts several operations per visit, which a mix cannot honour.</summary>
[LoadMix(Workers = 1, DurationSeconds = 0.1, WarmupSeconds = 0)]
public class CountsOperationsInAVisit
{
    [User]
    public Task Reads() => Task.CompletedTask;

    [User(OperationsPerInvoke = 10)]
    public Task ReadsTenPages() => Task.CompletedTask;
}
