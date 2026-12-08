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
    private readonly Lock _disposing = new();
    private bool _anyAbandoned;
    private bool _phaseUnsettled;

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
        return ErrorTally.Count(Task.WhenAll(setups).GetAwaiter().GetResult().OfType<string>());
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
        _anyAbandoned = true;
        _states[index] = new WorkerState(index);
    }

    /// <summary>
    /// Whether a worker may still be inside a call, which may use any value, its own or one it reached another way: one
    /// was abandoned in a call, or a phase ended with an exception before it knew every worker had left its calls. Then
    /// <see cref="DisposeValues"/> disposes nothing, and nothing else the calls use may be cleaned up.
    /// </summary>
    public bool MayBeInCalls => _anyAbandoned || _phaseUnsettled;

    /// <summary>A phase is about to start workers: until it settles them, they may be in calls.</summary>
    internal void PhaseStarting() => _phaseUnsettled = true;

    /// <summary>The phase knows every worker has left its calls, or was abandoned in one.</summary>
    internal void PhaseSettled() => _phaseUnsettled = false;

    /// <summary>
    /// Disposes every value the workers keep that is <see cref="IDisposable"/> or <see cref="IAsyncDisposable"/>, once
    /// however many workers keep it (the same object, or equal copies of a struct), and forgets them all, so a second
    /// call disposes nothing. Values go in the reverse of the order their keys were first kept, by any worker, so a
    /// value built on another goes first, even when several workers share the other. While a worker may still be
    /// inside a call (<see cref="MayBeInCalls"/>), it disposes nothing. A value that throws, while being compared or
    /// disposed, keeps no other from being disposed; a struct that cannot be compared is disposed all the same.
    /// </summary>
    /// <returns>Why values failed to dispose or to be compared, the most common reason first; empty when none did.</returns>
    public IReadOnlyList<ErrorCount> DisposeValues()
    {
        if (MayBeInCalls) return [];
        var failures = new List<string>();
        foreach (var value in NewestFirst(TakeDisposables(), failures))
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
        return ErrorTally.Count(failures);
    }

    /// <summary>
    /// Takes every disposable value from every worker before any is disposed, under one lock: a value whose disposal
    /// disposes the values again, or a second disposal at the same time, finds none left.
    /// </summary>
    private (object Value, long Place)[] TakeDisposables()
    {
        lock (_disposing)
            return [.. _states.SelectMany(state => state.TakeValues()).Where(kept => kept.Value is IDisposable or IAsyncDisposable).Select(kept => (kept.Value!, kept.Place))];
    }

    /// <summary>
    /// Each value once, the last kept first. A value kept more than once, by several workers or as equal copies of a
    /// struct, takes the place it was first kept in. All are compared before any is disposed, since disposing a struct
    /// can change how it compares.
    /// </summary>
    private static List<object> NewestFirst((object Value, long Place)[] kept, List<string> failures)
    {
        var objects = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var structs = new HashSet<object>();
        var values = new List<object>();
        foreach (var (value, _) in kept.OrderBy(entry => entry.Place))
            if (IsFirst(value, value.GetType().IsValueType ? structs : objects, failures)) values.Add(value);
        values.Reverse();
        return values;
    }

    /// <summary>Whether no value seen before equals this one; a value that cannot be compared counts as new.</summary>
    private static bool IsFirst(object value, HashSet<object> seen, List<string> failures)
    {
        try
        {
            return seen.Add(value);
        }
        catch (Exception exception)
        {
            failures.Add(ErrorTally.ReasonOf(exception));
            return true;
        }
    }

    private static void Dispose(object value)
    {
        if (value is IAsyncDisposable asyncDisposable) asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
        else ((IDisposable)value).Dispose();
    }
}
