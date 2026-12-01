namespace LoadDotNet.Core.Workloads;

/// <summary>One call of the code under load. Sync calls run on dedicated threads; async calls are awaited on the thread pool.</summary>
public abstract record Workload
{
    private Workload()
    {
    }

    /// <summary>Picks the function for this kind of workload; every kind has one, so no case is ever missing.</summary>
    internal abstract T Match<T>(Func<Sync, T> sync, Func<Async, T> async);

    /// <summary>A call that completes before it returns.</summary>
    /// <param name="Call">The code under load. An exception counts as a failed call.</param>
    public sealed record Sync(Action Call) : Workload
    {
        internal override T Match<T>(Func<Sync, T> sync, Func<Async, T> async) => sync(this);
    }

    /// <summary>A call that completes when its <see cref="ValueTask"/> completes.</summary>
    /// <param name="Call">The code under load. An exception, thrown or awaited, counts as a failed call.</param>
    public sealed record Async(Func<ValueTask> Call) : Workload
    {
        internal override T Match<T>(Func<Sync, T> sync, Func<Async, T> async) => async(this);
    }
}
