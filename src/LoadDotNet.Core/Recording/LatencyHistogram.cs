using System.Numerics;

namespace LoadDotNet.Core.Recording;

/// <summary>
/// Counts recorded values in log-linear buckets: values below 128 are exact, larger ones share a bucket with values
/// less than 1/128 (0.8 %) apart. Recording is one array increment. Memory grows with the range of values seen,
/// 1 KiB per power of two, not with the number of values.
/// </summary>
/// <remarks>Not thread-safe: give each writer its own histogram and <see cref="Add"/> them afterwards.</remarks>
public sealed class LatencyHistogram
{
    private const int SubBucketBits = 7;
    private const int SubBucketCount = 1 << SubBucketBits;
    private const int RowCount = 64 - SubBucketBits;

    // Row 0 holds the values 0..127 exactly; row r > 0 holds 128 buckets of width 2^(r-1).
    private readonly long[]?[] _rows = new long[]?[RowCount];

    /// <summary>Number of recorded values.</summary>
    public long Count { get; private set; }

    /// <summary>Largest recorded value, exact; 0 when nothing was recorded.</summary>
    public long Max { get; private set; }

    /// <summary>Records one value. Negative values are recorded as 0.</summary>
    public void Record(long value)
    {
        value = Math.Max(value, 0);
        var (row, column) = Bucket(value);
        (_rows[row] ??= new long[SubBucketCount])[column]++;
        Count++;
        Max = Math.Max(Max, value);
    }

    /// <summary>Adds every value recorded by <paramref name="other"/> to this histogram.</summary>
    public void Add(LatencyHistogram other)
    {
        ArgumentNullException.ThrowIfNull(other);
        for (var row = 0; row < RowCount; row++)
        {
            if (other._rows[row] is { } source)
                AddRow(_rows[row] ??= new long[SubBucketCount], source);
        }
        Count += other.Count;
        Max = Math.Max(Max, other.Max);
    }

    /// <summary>
    /// The smallest value that at least <paramref name="percentile"/> % of the recorded values do not exceed,
    /// within one bucket: never below the exact value and less than 1/128 above it. 0 when nothing was recorded.
    /// </summary>
    /// <param name="percentile">Greater than 0 and at most 100.</param>
    public long ValueAtPercentile(double percentile)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(percentile);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percentile, 100);
        if (Count == 0) return 0;
        // Decimal, not double: 7 % of 100 must be rank 7, and in doubles it comes out as 7.000000000000001.
        var rank = Math.Max(1, (long)Math.Ceiling((decimal)percentile * Count / 100));
        var (row, column) = BucketOfRank(rank);
        return Math.Min(UpperBound(row, column), Max);
    }

    /// <summary>The bucket holding the value of the given rank; it exists because rank is at most <see cref="Count"/>.</summary>
    private (int Row, int Column) BucketOfRank(long rank)
    {
        long seen = 0;
        for (var row = 0; ; row++)
        {
            if (_rows[row] is not { } counts) continue;
            for (var column = 0; column < SubBucketCount; column++)
            {
                seen += counts[column];
                if (seen >= rank) return (row, column);
            }
        }
    }

    private static void AddRow(long[] target, long[] source)
    {
        for (var i = 0; i < SubBucketCount; i++) target[i] += source[i];
    }

    private static (int Row, int Column) Bucket(long value)
    {
        if (value < SubBucketCount) return (0, (int)value);
        var shift = 63 - BitOperations.LeadingZeroCount((ulong)value) - SubBucketBits;
        // Stryker disable once Bitwise : value is at least 128 here, so >> and >>> give the same result (equivalent mutant).
        return (shift + 1, (int)(value >> shift) - SubBucketCount);
    }

    /// <summary>Largest value of a bucket. The top row's last bucket ends at <see cref="long.MaxValue"/>: the shift wraps to it.</summary>
    private static long UpperBound(int row, int column) =>
        row == 0 ? column : ((column + SubBucketCount + 1L) << (row - 1)) - 1;
}
