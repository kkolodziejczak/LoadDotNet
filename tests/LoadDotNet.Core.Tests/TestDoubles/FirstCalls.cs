using System.Collections.Concurrent;
using LoadDotNet.Core.Workers;

namespace LoadDotNet.Core.Tests.TestDoubles;

/// <summary>
/// Holds each worker's first call until every worker has made one. Workers share a manual clock, and on a busy machine
/// one worker can use up the whole window before another starts; held, none can.
/// </summary>
internal sealed class FirstCalls(int workers)
{
    private readonly ConcurrentDictionary<int, bool> _arrived = new();

    public void Arrive(WorkerState state)
    {
        if (_arrived.TryAdd(state.Index, true))
            Assert.True(SpinWait.SpinUntil(() => _arrived.Count == workers, TimeSpan.FromSeconds(30)), "Not every worker made a call.");
    }
}
