namespace LoadDotNet.Core.Workers;

/// <summary>
/// What belongs to one worker of a load test. Its calls reach it through <see cref="Current"/>, which follows them
/// across awaits.
/// </summary>
public sealed class WorkerState
{
    private static readonly AsyncLocal<WorkerState?> CurrentState = new();

    private string? _failure;

    internal WorkerState(int index) => Index = index;

    /// <summary>The state of the worker this code runs for; null outside a load test's worker.</summary>
    public static WorkerState? Current => CurrentState.Value;

    /// <summary>Which worker this is: from 0 to the number of workers minus 1.</summary>
    public int Index { get; }

    /// <summary>
    /// Marks the call this worker is making as failed: it counts as an error with this reason and is not timed, as if it
    /// had thrown, but it runs on to its end. The first reason a call gives is the one counted.
    /// </summary>
    /// <param name="reason">Why the call failed, such as "HTTP 503"; not empty.</param>
    public void Fail(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Interlocked.CompareExchange(ref _failure, reason, null);
    }

    /// <summary>Makes this the state of the code that runs from here on, until the calling method returns.</summary>
    internal void MakeCurrent() => CurrentState.Value = this;

    /// <summary>The reason the call that just returned gave for failing, or null; the next call starts without one.</summary>
    internal string? TakeFailure() => Interlocked.Exchange(ref _failure, null);
}
