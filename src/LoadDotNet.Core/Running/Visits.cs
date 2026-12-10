using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Running;

/// <summary>What an async worker calls: one call each time, or, for a mix, a visit of a user type picked by share.</summary>
internal sealed class Visits
{
    private readonly Func<ValueTask>[] _calls;

    /// <summary>For each user type, the end of its range among the picks: shares 3 and 1 give 3 and 4.</summary>
    private readonly int[] _shareEnds;

    private Visits(Func<ValueTask>[] calls, int[] shareEnds, string[]? userNames)
    {
        _calls = calls;
        _shareEnds = shareEnds;
        UserNames = userNames;
    }

    /// <summary>The names of the user types; null when this is not a mix.</summary>
    public string[]? UserNames { get; }

    public static Visits Of(Func<ValueTask> call) => new([call], [1], null);

    public static Visits Of(Mix mix)
    {
        var ends = new int[mix.Users.Count];
        for (int user = 0, end = 0; user < ends.Length; user++) ends[user] = end += mix.Users[user].Share;
        return new([.. mix.Users.Select(user => user.Visit)], ends, [.. mix.Users.Select(user => user.Name)]);
    }

    /// <summary>The user type whose visit comes next, picked by share from the worker's own sequence; 0 when there is one.</summary>
    public int Pick(WorkerState worker)
    {
        if (_calls.Length == 1) return 0;
        // The first user type whose range ends after the pick: the ends rise strictly, since every share is at least 1.
        var found = Array.BinarySearch(_shareEnds, worker.Pick(_shareEnds[^1]) + 1);
        return found >= 0 ? found : ~found;
    }

    public Func<ValueTask> CallOf(int user) => _calls[user];
}
