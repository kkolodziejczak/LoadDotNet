namespace LoadDotNet.Tests.Benchmarks;

/// <summary>A mix whose second user type is a sync method, which cannot await its steps.</summary>
[LoadMix(Workers = 1, DurationSeconds = 0.1, WarmupSeconds = 0)]
public class HasASyncUser
{
    [User]
    public Task VisitsFirst() => Task.CompletedTask;

    [User]
    public void VisitsWithoutAwaiting()
    {
    }
}
