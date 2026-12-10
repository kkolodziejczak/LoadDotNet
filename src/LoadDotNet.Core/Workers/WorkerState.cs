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

    /// <summary>The step this code runs inside, which follows it across awaits as the worker does; null outside any.</summary>
    private static readonly AsyncLocal<RunningStep?> CurrentStep = new();

    /// <summary>The place of the last key first kept, counted across every worker.</summary>
    private static long _lastPlace;

    /// <summary>
    /// The most step names a worker takes: a step named from data, such as an id, would make a new step, and a new row
    /// in every result, each time.
    /// </summary>
    internal const int MaxStepNames = 100;

    private readonly Lock _adding = new();
    private readonly Lock _stepping = new();
    private readonly Random _random;
    private readonly HashSet<string> _stepNames = new(StringComparer.Ordinal);
    private Entry[] _values = [];
    private string? _failure;
    private List<StepRecord>? _steps;
    private TimeProvider? _time;

    internal WorkerState(int index)
    {
        Index = index;
        _random = new Random(index);
    }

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
        MarkFailed(reason);
    }

    /// <summary>Fails the call, and the step this code runs inside with the steps around it, not steps running beside it.</summary>
    private void MarkFailed(string reason)
    {
        CurrentStep.Value?.Fail();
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

    private static void ThrowIfNoText(string reason) => ThrowIfNoText(reason, nameof(reason), "A reason");

    private static void ThrowIfNoText(string text, string parameter, string what)
    {
        ArgumentNullException.ThrowIfNull(text, parameter);
        if (!ErrorTally.HasText(text)) throw new ArgumentException($"{what} needs some text, not only white space or control characters.", parameter);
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

    /// <summary>
    /// Runs one step of the call the current worker is making, and times it on its own: the results show each step apart
    /// from the call, and the time between steps, such as a <see cref="Pause"/>, counts for none of them. A step fails,
    /// and is counted, not timed, when it throws or when <see cref="Fail"/> is called inside it, as do the steps around
    /// it, but not steps running beside it; the call fails with it, even when it catches what the step threw. Outside a
    /// load phase, as in a setup or a micro-benchmark, the step just runs.
    /// </summary>
    /// <typeparam name="T">What the step returns.</typeparam>
    /// <param name="name">
    /// How the results name the step; some text. Steps with the same name are counted together. A worker takes up to
    /// 100 names; a step with one more fails its call and throws without running: name a step by what it does, such as
    /// "GET /orders/{id}", not by its data.
    /// </param>
    /// <param name="step">The step.</param>
    /// <returns>What the step returned; what it threw is thrown again.</returns>
    public static async Task<T> Step<T>(string name, Func<Task<T>> step)
    {
        ArgumentNullException.ThrowIfNull(step);
        T result = default!;
        // A block body: an expression lambda's value would make it a Func<Task<T>>, and this would call itself.
        // Stryker disable once Boolean : steps run on the thread pool, which has no context to return to.
        await Step(name, async () => { result = await step().ConfigureAwait(false); }).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc cref="Step{T}"/>
    /// <returns>The step; what it threw is thrown again.</returns>
    // Stryker disable Boolean : steps run on the thread pool, which has no context to return to.
    public static async Task Step(string name, Func<Task> step)
    {
        ThrowIfNoText(name, nameof(name), "A step's name");
        ArgumentNullException.ThrowIfNull(step);
        if (Current is not { _time: { } time } worker)
        {
            await step().ConfigureAwait(false);
            return;
        }
        worker.TakeName(name);
        // Set inside this method, so it holds for the step's own flow and ends when this returns.
        var running = CurrentStep.Value = new RunningStep(CurrentStep.Value);
        var started = time.GetTimestamp();
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            worker.MarkFailed(ErrorTally.ReasonOf(exception));
            worker.Log(name, null);
            throw;
        }
        var nanoseconds = (long)((time.GetTimestamp() - started) * (1e9 / time.TimestampFrequency));
        worker.Log(name, running.Failed ? null : nanoseconds);
    }
    // Stryker restore Boolean

    /// <summary>
    /// Waits for a time picked at random from <paramref name="shortest"/> to <paramref name="longest"/>, as a user
    /// reading a page does; each worker picks from its own seeded sequence, on its phase's clock. It is not timed as a
    /// step, but it is part of the visit, and a visit still pausing when the window ends is waited for like any other
    /// call. Outside a load phase, as in a setup or a micro-benchmark, it returns at once: nothing there would time it.
    /// </summary>
    /// <param name="shortest">The shortest wait; zero or more.</param>
    /// <param name="longest">The longest wait; at least <paramref name="shortest"/>.</param>
    public static Task Pause(TimeSpan shortest, TimeSpan longest)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(shortest, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(longest, shortest);
        if (Current is not { _time: { } time } worker) return Task.CompletedTask;
        double fraction;
        lock (worker._stepping) fraction = worker._random.NextDouble();
        return Task.Delay(shortest + ((longest - shortest) * fraction), time);
    }

    /// <summary>Picks a number from 0 to <paramref name="below"/> minus 1 from this worker's seeded sequence.</summary>
    internal int Pick(int below)
    {
        lock (_stepping) return _random.Next(below);
    }

    /// <summary>Takes a step's name, unless the worker took <see cref="MaxStepNames"/> others: then fails the call and throws.</summary>
    private void TakeName(string name)
    {
        lock (_stepping)
        {
            if (_stepNames.Contains(name) || (_stepNames.Count < MaxStepNames && _stepNames.Add(name))) return;
        }
        var tooMany = new InvalidOperationException(
            $"A worker names at most {MaxStepNames} steps; name a step by what it does, such as \"GET /orders/{{id}}\", not by its data.");
        MarkFailed(ErrorTally.ReasonOf(tooMany));
        throw tooMany;
    }

    private void Log(string name, long? latencyNanoseconds)
    {
        lock (_stepping) (_steps ??= []).Add(new StepRecord(name, latencyNanoseconds));
    }

    /// <summary>The steps logged since the last time they were taken, and forgets them.</summary>
    internal StepRecord[] TakeSteps()
    {
        // A call that took no step pays one read, not a lock; one that did logged its steps before it returned.
        if (Volatile.Read(ref _steps) is null) return [];
        lock (_stepping)
        {
            if (_steps is not { Count: > 0 } steps) return [];
            _steps = null;
            return [.. steps];
        }
    }

    /// <summary>
    /// Makes this the state of the code that runs from here on, until the calling method returns: the calls of a load
    /// phase, whose steps are timed on its clock, or with no clock a setup, whose steps just run.
    /// </summary>
    internal void MakeCurrent(TimeProvider? time = null)
    {
        _time = time;
        CurrentState.Value = this;
    }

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

    /// <summary>A step being run: whether it failed, and the step it runs inside, which fails with it.</summary>
    private sealed class RunningStep(RunningStep? around)
    {
        private volatile bool _failed;

        public bool Failed => _failed;

        public void Fail()
        {
            _failed = true;
            around?.Fail();
        }
    }
}
