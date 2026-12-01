using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.TestDoubles;

/// <summary>Workloads whose cost is set on a <see cref="ManualTime"/>, counting how they were called.</summary>
internal sealed class Calls(ManualTime time)
{
    private long _count;
    private long _failures;

    public long Count => Interlocked.Read(ref _count);

    public long Failures => Interlocked.Read(ref _failures);

    /// <summary>Every call takes <paramref name="cost"/>.</summary>
    public Workload.Sync Taking(TimeSpan cost) => new(() => Take(cost));

    /// <summary>The async twin of <see cref="Taking"/>; completes without yielding.</summary>
    public Workload.Async TakingAsync(TimeSpan cost) => new(() =>
    {
        Take(cost);
        return ValueTask.CompletedTask;
    });

    /// <summary>Call n takes the n-th of <paramref name="costs"/>, starting over after the last.</summary>
    public Workload.Sync TakingInTurn(TimeSpan[] costs) => new(() =>
    {
        var cost = costs[Count % costs.Length];
        Take(cost);
    });

    /// <summary>Every call takes <paramref name="cost"/>; every <paramref name="every"/>-th one then throws.</summary>
    public Workload.Sync Failing(int every, TimeSpan cost) => new(() =>
    {
        if (Take(cost) % every == 0) Fail();
    });

    /// <summary>The async twin of <see cref="Failing"/>: the failure surfaces when the call is awaited.</summary>
    public Workload.Async FailingAsync(int every, TimeSpan cost) => new(async () =>
    {
        await Task.Yield();
        if (Take(cost) % every == 0) Fail();
    });

    private long Take(TimeSpan cost)
    {
        time.Advance(cost);
        return Interlocked.Increment(ref _count);
    }

    private void Fail()
    {
        Interlocked.Increment(ref _failures);
        throw new InvalidOperationException("planned failure");
    }
}
