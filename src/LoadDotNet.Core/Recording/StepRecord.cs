namespace LoadDotNet.Core.Recording;

/// <summary>One step a call took.</summary>
/// <param name="Name">The step's name.</param>
/// <param name="LatencyNanoseconds">How long it took; null when it failed, which is counted, not timed.</param>
internal readonly record struct StepRecord(string Name, long? LatencyNanoseconds);
