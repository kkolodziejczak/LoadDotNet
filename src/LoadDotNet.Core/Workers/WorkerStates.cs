using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Workers;

/// <summary>
/// The workers of one load test, each with its own <see cref="WorkerState"/>. Pass the same instance to each phase of
/// the test, one after another, and worker i keeps its values from one phase to the next.
/// </summary>
public sealed class WorkerStates
{
    private readonly WorkerState[] _states;

    /// <summary>Creates the states of every worker, none of them set up yet.</summary>
    /// <param name="count">How many workers; at least 1.</param>
    public WorkerStates(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        _states = Enumerable.Range(0, count).Select(index => new WorkerState(index)).ToArray();
    }

    /// <summary>How many workers.</summary>
    public int Count => _states.Length;

    internal WorkerState this[int index] => _states[index];

    /// <summary>
    /// Runs a setup for each worker that has none that succeeded yet, all at once and each as that worker: what it keeps
    /// in <see cref="WorkerState.Current"/> stays with the worker. A setup fails as a call does, by throwing or through
    /// <see cref="WorkerState.Fail"/>; a later call runs it again for the workers it failed for.
    /// </summary>
    /// <param name="setup">The setup.</param>
    /// <returns>Why setups failed, the most common reason first; empty when none did.</returns>
    public IReadOnlyList<ErrorCount> SetUp(Workload setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var setups = _states.Where(state => !state.IsSetUp).Select(state => Task.Run(() => SetUpOne(state, setup))).ToArray();
        var failures = new ErrorTally();
        foreach (var failure in Task.WhenAll(setups).GetAwaiter().GetResult().OfType<string>()) failures.Add(failure);
        return ErrorTally.Merge([failures]);
    }

    private static async Task<string?> SetUpOne(WorkerState state, Workload setup)
    {
        state.MakeCurrent();
        Exception? thrown = null;
        try
        {
            // Stryker disable once Boolean : setups run on the thread pool, which has no context to return to.
            await setup.Match(sync => Call(sync.Call), async => async.Call()).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            thrown = exception;
        }
        var failure = state.FailureOf(thrown);
        state.IsSetUp = failure is null;
        return failure;
    }

    private static ValueTask Call(Action call)
    {
        call();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// A worker abandoned inside a call keeps its state, which that call may still use; its place gets a new one, which
    /// the next <see cref="SetUp"/> sets up.
    /// </summary>
    internal void Replace(int index)
    {
        AnyAbandoned = true;
        _states[index] = new WorkerState(index);
    }

    /// <summary>
    /// Whether a worker was abandoned inside a call. Its call may still run and use any value, its own or one it
    /// reached another way, so from then on <see cref="DisposeValues"/> disposes nothing.
    /// </summary>
    public bool AnyAbandoned { get; private set; }

    /// <summary>
    /// Disposes every value the workers keep that can be disposed, newest first, each one once however many workers
    /// keep it (equal copies of a struct count as one), and forgets them all, so a second call disposes nothing. Call it
    /// when no worker is inside a call. Once a worker was abandoned (<see cref="AnyAbandoned"/>), it disposes nothing.
    /// A value that throws while being disposed keeps no other from being disposed.
    /// </summary>
    /// <returns>Why values failed to dispose, the most common reason first; empty when none did.</returns>
    public IReadOnlyList<ErrorCount> DisposeValues()
    {
        if (AnyAbandoned) return [];
        // Every value is taken before any is disposed: a value whose disposal disposes the values again finds none left.
        var values = _states.SelectMany(state => state.TakeValues()).Reverse().Distinct(KeptValueEquality.Instance).ToArray();
        var failures = new ErrorTally();
        foreach (var value in values)
        {
            try
            {
                Dispose(value);
            }
            catch (Exception exception)
            {
                failures.Add(ErrorTally.ReasonOf(exception));
            }
        }
        return ErrorTally.Merge([failures]);
    }

    private static void Dispose(object? value)
    {
        if (value is IAsyncDisposable asyncDisposable) asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
        else if (value is IDisposable disposable) disposable.Dispose();
    }
}
