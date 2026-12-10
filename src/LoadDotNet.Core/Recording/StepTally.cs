namespace LoadDotNet.Core.Recording;

/// <summary>What one worker saw of one step, or of one user type's whole visits. Owned by that worker alone.</summary>
/// <param name="User">Which user type of the mix; 0 for a workload that is not a mix.</param>
/// <param name="Step">The step; null for the whole visit.</param>
internal sealed class StepTally(int User, string? Step)
{
    public int User { get; } = User;

    public string? Step { get; } = Step;

    public long Count { get; private set; }

    public long Errors { get; private set; }

    public LatencyHistogram Latency { get; } = new();

    /// <param name="latencyNanoseconds">How long it took; null when it failed.</param>
    public void Add(long? latencyNanoseconds)
    {
        Count++;
        if (latencyNanoseconds is { } latency) Latency.Record(latency);
        else Errors++;
    }
}
