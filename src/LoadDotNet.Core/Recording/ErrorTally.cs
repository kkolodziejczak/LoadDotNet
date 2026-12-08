using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace LoadDotNet.Core.Recording;

/// <summary>
/// One worker's failed calls by reason. Owned by that worker alone while it runs. It holds up to
/// <see cref="MaxReasons"/> reasons, so messages that differ in every call (an id, a time) cannot fill the memory. Once
/// it is full, a new reason takes the place of the least common one (the Space-Saving algorithm): a reason that fails
/// more than one call in <see cref="MaxReasons"/> is always held, however many others came first. Each reported count
/// is the calls that failed for the reason while it was held: exact until a reason is replaced, and never more than
/// the truth. The worker still counts every error; the errors no count holds show as the difference.
/// </summary>
internal sealed class ErrorTally
{
    public const int MaxReasons = 64;
    public const int MaxReasonLength = 200;

    /// <summary>
    /// How much of a reason is laid out, from its first character of text: enough for <see cref="MaxReasonLength"/>
    /// characters once white space is laid out, so a failed call that gives a whole response body lays out no more of it
    /// than that.
    /// </summary>
    private const int MaxReadLength = 4 * MaxReasonLength;

    // Stryker disable once Arithmetic : the last characters, U+FFFE and U+FFFF, are neither white space nor control characters.
    private static readonly char[] SeparatorChars =
        [.. Enumerable.Range(0, char.MaxValue + 1).Select(code => (char)code).Where(c => char.IsWhiteSpace(c) || char.IsControl(c))];

    private static readonly SearchValues<char> Separators = SearchValues.Create(SeparatorChars);

    private readonly Dictionary<string, Held> _held = new(StringComparer.Ordinal);
    private bool _replacedAny;

    /// <summary>
    /// The reason of a call that threw: the exception's type and the start of its message, no more of it than a reason
    /// reads. An exception whose message cannot be read, or is null, gives its type alone.
    /// </summary>
    public static string ReasonOf(Exception exception)
    {
        string? message;
        try
        {
            message = exception.Message;
        }
        catch (Exception)
        {
            return exception.GetType().Name;
        }
        return message is null
            ? exception.GetType().Name
            : string.Concat(exception.GetType().Name, ": ", message.AsSpan(0, Math.Min(message.Length, MaxReadLength)));
    }

    /// <summary>Whether a reason has text: a character that is neither white space nor a control character.</summary>
    public static bool HasText(string reason) => reason.AsSpan().ContainsAnyExcept(Separators);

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
        _replacedAny = true;
        return least.Value.Rank;
    }

    /// <summary>
    /// The reasons of every tally, the most common first; reasons that read the same are counted together. Once any
    /// tally replaced a reason, every count is a lower bound: the replaced reason's calls may belong to any of them.
    /// </summary>
    public static IReadOnlyList<ErrorCount> Merge(IReadOnlyCollection<ErrorTally> tallies)
    {
        var atLeast = tallies.Any(tally => tally._replacedAny);
        return MostCommonFirst(tallies
            .SelectMany(tally => tally._held)
            .GroupBy(held => held.Key, held => held.Value.Count, StringComparer.Ordinal)
            .Select(reason => new ErrorCount(reason.Key, reason.Sum(), atLeast)));
    }

    /// <summary>
    /// Every reason counted exactly, the most common first, laid out as <see cref="Add"/> lays it out. For failures there
    /// are only a few of, one per worker or per value, such as failed setups; a tally bounds the many failed calls.
    /// </summary>
    public static IReadOnlyList<ErrorCount> Count(IEnumerable<string> reasons) =>
        MostCommonFirst(reasons
            .GroupBy(OneLine, StringComparer.Ordinal)
            .Select(reason => new ErrorCount(reason.Key, reason.LongCount())));

    private static ErrorCount[] MostCommonFirst(IEnumerable<ErrorCount> counts) =>
        [.. counts.OrderByDescending(count => count.Count).ThenBy(count => count.Reason, StringComparer.Ordinal)];

    /// <summary>
    /// The reason on one line: runs of white space and control characters become one space, and a reason longer than
    /// <see cref="MaxReasonLength"/> ends in "…", never in half a character. Only failed calls pay for it: they lay out
    /// no more than <see cref="MaxReadLength"/> characters, and look past those only for more text.
    /// </summary>
    private static string OneLine(string reason)
    {
        var start = reason.AsSpan().IndexOfAnyExcept(Separators);
        // Stryker disable once String : every reason has text: Fail refuses one without, and an exception's starts with its type.
        if (start < 0) return "";
        var end = Math.Min(reason.Length, start + MaxReadLength);
        var unread = reason.AsSpan(end).ContainsAnyExcept(Separators);
        var line = string.Join(' ', reason[start..end].Split(SeparatorChars, StringSplitOptions.RemoveEmptyEntries));
        return WellFormed(line.Length <= MaxReasonLength && !unread ? line : Cut(line));
    }

    /// <summary>
    /// The start of a line that goes on, ending in "…" within <see cref="MaxReasonLength"/> characters. The line has
    /// text, since it starts at the reason's first.
    /// </summary>
    private static string Cut(string line)
    {
        var kept = Math.Min(line.Length, MaxReasonLength - 1);
        if (char.IsHighSurrogate(line[kept - 1])) kept--;
        return string.Concat(line.AsSpan(0, kept), "…");
    }

    /// <summary>
    /// The line with each half of a surrogate pair that has no other half as U+FFFD, since a log written as UTF-8, such
    /// as BenchmarkDotNet's, refuses it.
    /// </summary>
    // Stryker disable once Conditional : encoding a well-formed line gives it back; the check only spares it the copy.
    private static string WellFormed(string line) =>
        line.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF') ? Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(line)) : line;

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
