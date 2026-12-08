using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using LoadDotNet.Core.Recording;

namespace LoadDotNet.Core.Workers;

/// <summary>
/// What belongs to one worker of a load test: the values it keeps for itself, such as its own client or login, and
/// whether the call it is making failed. Its setup and its calls reach it through <see cref="Current"/>, which follows
/// them across awaits.
/// </summary>
/// <remarks>
/// A worker's values belong to its setup and its calls, which run one after another. Code they start that runs on
/// after them, or alongside them, must not keep or fail anything here.
/// </remarks>
public sealed class WorkerState
{
    private static readonly AsyncLocal<WorkerState?> CurrentState = new();

    /// <summary>The place of the last key first kept, counted across every worker.</summary>
    private static long _lastPlace;

    private readonly Lock _adding = new();
    private Entry[] _values = [];
    private string? _failure;

    internal WorkerState(int index) => Index = index;

    /// <summary>The state of the worker this code runs for; null outside a load test's worker.</summary>
    public static WorkerState? Current => CurrentState.Value;

    /// <summary>Which worker this is: from 0 to the number of workers minus 1.</summary>
    public int Index { get; }

    /// <summary>Whether the worker's setup ran and succeeded since this state was created.</summary>
    internal bool IsSetUp { get; set; }

    /// <summary>
    /// Marks the call this worker is making as failed: it counts as an error with this reason and is not timed, as if it
    /// had thrown, but it runs on to its end. The first reason a call gives is the one counted.
    /// </summary>
    /// <param name="reason">Why the call failed, such as "HTTP 503"; some text, not only white space or control characters.</param>
    public void Fail(string reason)
    {
        ThrowIfNoText(reason);
        Interlocked.CompareExchange(ref _failure, reason, null);
    }

    /// <summary>
    /// Marks the call the current worker is making as failed, as <see cref="Fail"/> does; outside a worker, where there
    /// is no call to mark, returns false. The reason is checked either way.
    /// </summary>
    /// <param name="reason">Why the call failed, such as "HTTP 503"; some text, not only white space or control characters.</param>
    /// <returns>False when this code runs for no worker.</returns>
    public static bool TryFailCurrent(string reason)
    {
        if (Current is { } state)
        {
            state.Fail(reason);
            return true;
        }
        ThrowIfNoText(reason);
        return false;
    }

    private static void ThrowIfNoText(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        if (!ErrorTally.HasText(reason)) throw new ArgumentException("A reason needs some text, not only white space or control characters.", nameof(reason));
    }

    /// <summary>Finds the value this worker keeps for a key.</summary>
    /// <typeparam name="T">The type the value was kept as.</typeparam>
    /// <param name="key">The object the value belongs to, compared by reference.</param>
    /// <param name="value">The value; default when there is none.</param>
    /// <returns>True when the worker keeps a value for the key.</returns>
    public bool TryGetValue<T>(object key, [MaybeNullWhen(false)] out T value)
    {
        var box = Find<T>(key);
        value = box is null ? default : box.Value;
        return box is not null;
    }

    /// <summary>Keeps a value for a key, in place of any value kept for it before. Always use one type per key.</summary>
    /// <typeparam name="T">The type the value is kept as.</typeparam>
    /// <param name="key">The object the value belongs to, compared by reference.</param>
    /// <param name="value">The value.</param>
    public void SetValue<T>(object key, T value)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Find<T>(key) is { } kept)
        {
            kept.Value = value;
            return;
        }
        lock (_adding)
        {
            if (Find<T>(key) is { } keptMeanwhile) keptMeanwhile.Value = value;
            else Volatile.Write(ref _values, [.. _values, new Entry(key, new StrongBox<T>(value), Interlocked.Increment(ref _lastPlace))]);
        }
    }

    /// <summary>A value is held in a box of its own type, so changing it never allocates, a value type included.</summary>
    private StrongBox<T>? Find<T>(object key)
    {
        foreach (var entry in Volatile.Read(ref _values))
            if (ReferenceEquals(entry.Key, key)) return (StrongBox<T>)entry.Box;
        return null;
    }

    /// <summary>Makes this the state of the code that runs from here on, until the calling method returns.</summary>
    internal void MakeCurrent() => CurrentState.Value = this;

    /// <summary>
    /// Why the call that just returned failed, or null: the reason it gave, else what it threw. The exception is read
    /// only when the call gave no reason, since reading a custom exception's message can be slow. The next call starts
    /// without a reason, even one given while the message was read. Runs after every call, so a call that neither gave
    /// a reason nor threw costs one read.
    /// </summary>
    /// <param name="thrown">What the call threw, or null.</param>
    internal string? FailureOf(Exception? thrown)
    {
        if (TakeReason() is { } given) return given;
        if (thrown is null) return null;
        var reason = ErrorTally.ReasonOf(thrown);
        TakeReason();
        return reason;
    }

    // Stryker disable once Conditional : always exchanging gives the same result; the read only spares calls that gave no reason the cost.
    private string? TakeReason() => Volatile.Read(ref _failure) is null ? null : Interlocked.Exchange(ref _failure, null);

    /// <summary>
    /// Every value kept, with the place its key was first kept in among all workers' keys, and forgets them. Under the
    /// lock that adds values, so none added meanwhile is lost.
    /// </summary>
    internal (object? Value, long Place)[] TakeValues()
    {
        lock (_adding)
        {
            return [.. Interlocked.Exchange(ref _values, []).Select(entry => (entry.Box.Value, entry.Place))];
        }
    }

    private sealed record Entry(object Key, IStrongBox Box, long Place);
}
