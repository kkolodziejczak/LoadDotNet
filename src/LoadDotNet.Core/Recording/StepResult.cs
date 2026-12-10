namespace LoadDotNet.Core.Recording;

/// <summary>
/// What one step measured across every worker, or, with no <see cref="Step"/>, the whole visits of one user type.
/// </summary>
/// <param name="User">The user type of a mix; null for a workload that is not a mix.</param>
/// <param name="Step">The step; null for the whole visit, pauses included.</param>
/// <param name="Count">How many ran, failed ones included.</param>
/// <param name="Errors">How many failed. They are counted, not timed.</param>
/// <param name="LatencyNanoseconds">Latency of each one that succeeded, in nanoseconds.</param>
public sealed record StepResult(string? User, string? Step, long Count, long Errors, LatencyHistogram LatencyNanoseconds);
