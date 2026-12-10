namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A [User] method in a class with neither [LoadMix] nor [LoadTest], which BenchmarkDotNet would run alone.</summary>
public class HasALoneUser
{
    [User]
    public Task VisitsAlone() => Task.CompletedTask;
}
