namespace LoadDotNet.Core.Recording;

/// <summary>Calls that started in one second of the window.</summary>
/// <param name="Operations">Calls, failed ones included.</param>
/// <param name="Successes">Calls that did not fail.</param>
/// <param name="SuccessLatencyNanoseconds">Sum of the latency of the successful calls.</param>
public readonly record struct TimelineSecond(long Operations, long Successes, long SuccessLatencyNanoseconds);
