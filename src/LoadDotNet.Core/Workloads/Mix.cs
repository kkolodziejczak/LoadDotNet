using System.Globalization;

namespace LoadDotNet.Core.Workloads;

/// <summary>
/// Several kinds of users at once: each call of a worker is one visit of a user type picked by share, so a type with
/// share 3 makes about three times as many visits as one with share 1. Visits are awaited on the thread pool.
/// </summary>
public sealed class Mix
{
    /// <summary>How many user types a mix may have.</summary>
    public const int MaxUserTypes = 1_000;

    /// <summary>A mix.</summary>
    /// <param name="users">The user types: from 1 to <see cref="MaxUserTypes"/>, each with its own name.</param>
    public Mix(IReadOnlyList<UserType> users)
    {
        ArgumentNullException.ThrowIfNull(users);
        if (users.Count is 0 or > MaxUserTypes)
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"A mix has from 1 to {MaxUserTypes:N0} user types; this one has {users.Count:N0}."), nameof(users));
        if (users.Any(user => user is null)) throw new ArgumentException("A mix has no null user type.", nameof(users));
        if (users.GroupBy(user => user.Name, StringComparer.Ordinal).FirstOrDefault(name => name.Count() > 1) is { } twice)
            throw new ArgumentException($"Two user types are named '{twice.Key}'; each needs its own name.", nameof(users));
        Users = [.. users];
    }

    /// <summary>The user types, in the order the results list them.</summary>
    public IReadOnlyList<UserType> Users { get; }
}
