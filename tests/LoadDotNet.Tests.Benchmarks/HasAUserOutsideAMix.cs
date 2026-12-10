namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A [User] method in a class that is not a mix.</summary>
[LoadTest(Workers = 1, DurationSeconds = 0.1, WarmupSeconds = 0)]
public class HasAUserOutsideAMix
{
    [User]
    public Task VisitsAlone() => Task.CompletedTask;
}
