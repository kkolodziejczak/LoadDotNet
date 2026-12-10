namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A mix whose profile takes the name of the profile [User] brings, NotInAMix.</summary>
[LoadMix(Name = "NotInAMix", Workers = 1, DurationSeconds = 0.1, WarmupSeconds = 0)]
public class NamesItsMixNotInAMix
{
    [User]
    public Task Visits() => Task.CompletedTask;
}
