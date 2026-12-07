using LoadDotNet.Core.Running;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Running;

/// <summary>
/// Tests that need the thread pool to answer within a few milliseconds of real time. They run on their own, after the
/// other tests: tests running alongside can keep every pool thread busy for longer than that.
/// </summary>
[Collection(RealTime.Name)]
public class RealTimeLoadPhaseTests
{
    [Fact]
    public void Only_the_async_worker_stuck_in_a_call_is_abandoned_not_one_that_finished_its_calls()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;
        var workload = new Workload.Async(async () =>
        {
            if (Interlocked.Increment(ref entered) == 1) await release.Task;
            else await Task.Yield();
        });
        var profile = new LoadProfile(workers: 2, TimeSpan.FromMilliseconds(50)) { DrainTimeout = TimeSpan.FromMilliseconds(50) };

        var result = new LoadPhase(workload, profile).Run(TestContext.Current.CancellationToken);
        release.SetResult();

        Assert.Equal(1, result.AbandonedWorkers);
        Assert.True(result.Operations > 0);
    }
}

/// <summary>Tests in this collection run one at a time, with no other test running.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RealTime
{
    public const string Name = "Real time";
}
