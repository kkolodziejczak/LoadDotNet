using LoadDotNet.Core.Workers;

namespace LoadDotNet;

/// <summary>
/// A value each worker of a load job keeps for itself, such as its own client or login: declare it as a field, set it
/// in the [WorkerSetup] method, and read it in the [Benchmark] method. Each worker sees only its own value.
/// </summary>
/// <remarks>
/// When the case ends, before [GlobalCleanup], LoadDotNet disposes each value still kept that is
/// <see cref="IDisposable"/> or <see cref="IAsyncDisposable"/>, once however many workers keep it; do not keep a value
/// that something else still uses after that. A value replaced by setting <see cref="Value"/> again is no longer kept:
/// dispose it yourself. A worker's value belongs to its setup and its calls: code they start that runs on after them,
/// or alongside them, must not set it.
/// </remarks>
/// <typeparam name="T">The type of the value.</typeparam>
public sealed class WorkerLocal<T>
{
    /// <summary>This worker's value.</summary>
    /// <exception cref="InvalidOperationException">
    /// Read before this worker set it, or used outside a load job's worker, such as in a micro-benchmark job or in
    /// [GlobalSetup].
    /// </exception>
    public T Value
    {
        get => Worker.TryGetValue<T>(this, out var value)
            ? value
            : throw new InvalidOperationException(
                $"This WorkerLocal<{typeof(T).Name}> has no value for worker {Worker.Index}: set it in the [WorkerSetup] method, or in an earlier call of the same worker.");
        set => Worker.SetValue(this, value);
    }

    private static WorkerState Worker => WorkerState.Current ?? throw new InvalidOperationException(
        $"WorkerLocal<{typeof(T).Name}>.Value is only there for a load job's workers: in the [WorkerSetup] method and in the calls of a [LoadTest] job, not in a micro-benchmark job or in [GlobalSetup].");
}
