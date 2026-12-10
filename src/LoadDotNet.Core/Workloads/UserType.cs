namespace LoadDotNet.Core.Workloads;

/// <summary>One kind of user in a <see cref="Mix"/>: what a visit of theirs does, and how often they come.</summary>
public sealed class UserType
{
    /// <summary>How large a share may be; the shares of a mix add up to at most 1,000 times this.</summary>
    public const int MaxShare = 1_000_000;

    /// <summary>A user type.</summary>
    /// <param name="name">How the results name it; some text, unique in its mix.</param>
    /// <param name="share">Its share of the visits, against the other user types' shares: from 1 to <see cref="MaxShare"/>.</param>
    /// <param name="visit">One visit. An exception, thrown or awaited, counts as a failed visit.</param>
    public UserType(string name, int share, Func<ValueTask> visit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(share, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(share, MaxShare);
        ArgumentNullException.ThrowIfNull(visit);
        Name = name;
        Share = share;
        Visit = visit;
    }

    /// <summary>How the results name it.</summary>
    public string Name { get; }

    /// <summary>Its share of the visits, against the other user types' shares.</summary>
    public int Share { get; }

    /// <summary>One visit.</summary>
    public Func<ValueTask> Visit { get; }
}
