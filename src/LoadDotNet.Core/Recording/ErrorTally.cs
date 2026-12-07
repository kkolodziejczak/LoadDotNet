using System.Runtime.InteropServices;

namespace LoadDotNet.Core.Recording;

/// <summary>
/// One worker's failed calls by reason. Owned by that worker alone while it runs. It counts up to
/// <see cref="MaxReasons"/> reasons, so messages that differ in every call (an id, a time) cannot fill the memory; the
/// worker still counts every error, so the errors it could not place show as the difference.
/// </summary>
internal sealed class ErrorTally
{
    public const int MaxReasons = 64;
    public const int MaxReasonLength = 200;

    private readonly Dictionary<string, long> _counts = new(StringComparer.Ordinal);

    /// <summary>The reason of a call that threw: the exception's type and message.</summary>
    public static string ReasonOf(Exception exception) => $"{exception.GetType().Name}: {exception.Message}";

    public void Add(string reason)
    {
        if (_counts.Count == MaxReasons && !_counts.ContainsKey(reason)) return;
        CollectionsMarshal.GetValueRefOrAddDefault(_counts, reason, out _)++;
    }

    /// <summary>
    /// The reasons of every tally, each on one line and at most <see cref="MaxReasonLength"/> characters, the most common
    /// first. Reasons that read the same once laid out are counted together.
    /// </summary>
    public static IReadOnlyList<ErrorCount> Merge(IEnumerable<ErrorTally> tallies) =>
        tallies
            .SelectMany(tally => tally._counts)
            .GroupBy(count => OneLine(count.Key), count => count.Value, StringComparer.Ordinal)
            .Select(reason => new ErrorCount(reason.Key, reason.Sum()))
            .OrderByDescending(count => count.Count)
            .ThenBy(count => count.Reason, StringComparer.Ordinal)
            .ToArray();

    /// <summary>Runs of white space become one space, and a reason too long ends in "…", never in half a character.</summary>
    private static string OneLine(string reason)
    {
        var line = string.Join(' ', reason.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= MaxReasonLength) return line;
        var kept = char.IsHighSurrogate(line[MaxReasonLength - 2]) ? MaxReasonLength - 2 : MaxReasonLength - 1;
        return string.Concat(line.AsSpan(0, kept), "…");
    }
}
