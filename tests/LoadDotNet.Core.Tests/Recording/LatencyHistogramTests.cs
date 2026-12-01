using CsCheck;
using LoadDotNet.Core.Recording;

namespace LoadDotNet.Core.Tests.Recording;

public class LatencyHistogramTests
{
    // Small values (exact buckets and the first rows) as often as large ones.
    private static readonly Gen<long[]> Latencies = Gen.OneOf(Gen.Long[0, 300], Gen.Long[0, 1L << 40]).Array[1, 2_000];
    // In tenths of a percent, so the expected rank is computed with integers, independently of the code under test.
    private static readonly int[] PerMille = [1, 10, 70, 250, 500, 900, 990, 999, 1000];

    [Fact]
    public void A_percentile_is_never_below_the_exact_value_and_less_than_one_128th_above_it() =>
        Latencies.Sample(values =>
        {
            var histogram = Recorded(values);
            Array.Sort(values);
            return PerMille.All(perMille =>
            {
                var exact = values[NearestRank(perMille, values.Length) - 1];
                var reported = histogram.ValueAtPercentile(perMille / 10.0);
                return reported >= exact && reported <= exact + (exact / 128);
            });
        });

    [Fact]
    public void Count_and_max_are_exact() =>
        Latencies.Sample(values =>
        {
            var histogram = Recorded(values);
            return histogram.Count == values.Length && histogram.Max == values.Max();
        });

    [Fact]
    public void Adding_histograms_equals_recording_everything_in_one() =>
        Gen.Select(Latencies, Latencies).Sample((first, second) =>
        {
            var merged = Recorded(first);
            var added = Recorded(second);
            merged.Add(added);
            var single = Recorded([.. first, .. second]);
            return merged.Count == single.Count
                && merged.Max == single.Max
                && PerMille.All(perMille => merged.ValueAtPercentile(perMille / 10.0) == single.ValueAtPercentile(perMille / 10.0))
                && added.Count == second.Length && added.ValueAtPercentile(100) == second.Max();
        });

    [Fact]
    public void A_percentile_that_falls_exactly_on_a_value_reports_that_value()
    {
        var histogram = Recorded([.. Enumerable.Repeat(1L, 7), .. Enumerable.Repeat(100L, 93)]);

        Assert.Equal(1, histogram.ValueAtPercentile(7));
    }

    [Fact]
    public void An_empty_histogram_reports_zero()
    {
        var histogram = new LatencyHistogram();

        Assert.Equal(0, histogram.ValueAtPercentile(99));
    }

    [Fact]
    public void The_largest_long_is_recorded_exactly()
    {
        var histogram = Recorded([long.MaxValue]);

        Assert.Equal(long.MaxValue, histogram.ValueAtPercentile(100));
    }

    [Fact]
    public void A_negative_value_is_recorded_as_zero()
    {
        var histogram = Recorded([-5]);

        Assert.Equal(0, histogram.ValueAtPercentile(100));
    }

    [Fact]
    public void Adding_nothing_is_rejected() =>
        Assert.Throws<ArgumentNullException>(() => new LatencyHistogram().Add(null!));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100.01)]
    public void A_percentile_outside_0_to_100_is_rejected(double percentile) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new LatencyHistogram().ValueAtPercentile(percentile));

    private static LatencyHistogram Recorded(long[] values)
    {
        var histogram = new LatencyHistogram();
        foreach (var value in values) histogram.Record(value);
        return histogram;
    }

    private static int NearestRank(int perMille, int count) => Math.Max(1, (int)(((long)perMille * count + 999) / 1000));
}
