using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LoadDotNet.Core.Recording;

/// <summary>
/// One worker's failed calls by reason. Owned by that worker alone while it runs. It holds up to
/// <see cref="MaxReasons"/> reasons, so messages that differ in every call (an id, a time) cannot fill the memory. Once
/// it is full, a new reason takes the place of the least common one (the Space-Saving algorithm): a reason that fails
/// more than one call in <see cref="MaxReasons"/> is always held, however many others came first. Each reported count
/// is the calls that failed for the reason while it was held: exact for a reason never replaced, and never more than
/// the truth. The worker still counts every error; the errors no count holds show as the difference.
/// </summary>
internal sealed class ErrorTally
{
    public const int MaxReasons = 64;
    public const int MaxReasonLength = 200;

    private readonly Dictionary<string, Held> _held = new(StringComparer.Ordinal);

    /// <summary>
    /// The reason of a call that threw: the exception's type and message. An exception whose message cannot be read
    /// gives its type alone.
    /// </summary>
    public static string ReasonOf(Exception exception)
    {
        string message;
        try
        {
            message = exception.Message;
        }
        catch (Exception)
        {
            return exception.GetType().Name;
        }
        return $"{exception.GetType().Name}: {message}";
    }

    public void Add(string reason)
    {
        var line = OneLine(reason);
        ref var held = ref CollectionsMarshal.GetValueRefOrNullRef(_held, line);
        if (!Unsafe.IsNullRef(ref held))
        {
            held.Rank++;
            return;
        }
        var replaced = _held.Count == MaxReasons ? Replace() : 0;
        _held[line] = new Held(replaced + 1, replaced);
    }

    /// <summary>Drops the least common reason to make room; returns its rank, which the new reason starts above.</summary>
    private long Replace()
    {
        var least = _held.MinBy(held => held.Value.Rank);
        _held.Remove(least.Key);
        return least.Value.Rank;
    }

    /// <summary>The reasons of every tally, the most common first; reasons that read the same are counted together.</summary>
    public static IReadOnlyList<ErrorCount> Merge(IEnumerable<ErrorTally> tallies) =>
        tallies
            .SelectMany(tally => tally._held)
            .GroupBy(held => held.Key, held => held.Value.Count, StringComparer.Ordinal)
            .Select(reason => new ErrorCount(reason.Key, reason.Sum()))
            .OrderByDescending(count => count.Count)
            .ThenBy(count => count.Reason, StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// The reason on one line: runs of white space become one space, and a reason longer than
    /// <see cref="MaxReasonLength"/> ends in "…", never in half a character. Only failed calls pay for it.
    /// </summary>
    private static string OneLine(string reason)
    {
        var line = string.Join(' ', reason.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= MaxReasonLength) return line;
        var kept = char.IsHighSurrogate(line[MaxReasonLength - 2]) ? MaxReasonLength - 2 : MaxReasonLength - 1;
        return string.Concat(line.AsSpan(0, kept), "…");
    }

    /// <summary>
    /// A reason held: its rank, which decides what is replaced, and the rank of the reason it replaced, which it started
    /// above. The calls that failed for it while it was held are the difference.
    /// </summary>
    private struct Held(long rank, long startedAbove)
    {
        public long Rank = rank;

        public readonly long Count => Rank - startedAbove;
    }
}
