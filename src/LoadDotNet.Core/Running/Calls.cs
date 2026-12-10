using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Running;

/// <summary>
/// What a phase's workers call: a sync call, run on dedicated threads; or async visits, awaited on the thread pool,
/// each of a user type picked by share when they come from a mix.
/// </summary>
internal sealed class Calls
{
    private readonly Func<ValueTask>[] _visits;

    /// <summary>For each user type, the end of its range among the picks: shares 3 and 1 give 3 and 4.</summary>
    private readonly int[] _shareEnds;

    private Calls(Action? sync, Func<ValueTask>[] visits, int[] shareEnds, string[]? userNames)
    {
        Sync = sync;
        _visits = visits;
        _shareEnds = shareEnds;
        UserNames = userNames;
    }

    /// <summary>The call of a sync workload; null when the calls are async.</summary>
    public Action? Sync { get; }

    /// <summary>The names of the user types; null when the calls are not a mix.</summary>
    public string[]? UserNames { get; }

    public static Calls Of(Workload workload) => workload.Match(
        sync => new Calls(sync.Call, [], [], null),
        async => new Calls(null, [async.Call], [1], null));

    public static Calls Of(Mix mix)
    {
        var ends = new int[mix.Users.Count];
        for (int user = 0, end = 0; user < ends.Length; user++) ends[user] = end += mix.Users[user].Share;
        return new(null, [.. mix.Users.Select(user => user.Visit)], ends, [.. mix.Users.Select(user => user.Name)]);
    }

    /// <summary>The user type whose visit comes next, picked by share from the worker's own sequence; 0 when there is one.</summary>
    public int Pick(WorkerState worker)
    {
        if (_visits.Length == 1) return 0;
        // The first user type whose range ends after the pick: the ends rise strictly, since every share is at least 1.
        var found = Array.BinarySearch(_shareEnds, worker.Pick(_shareEnds[^1]) + 1);
        return found >= 0 ? found : ~found;
    }

    public Func<ValueTask> VisitOf(int user) => _visits[user];
}
