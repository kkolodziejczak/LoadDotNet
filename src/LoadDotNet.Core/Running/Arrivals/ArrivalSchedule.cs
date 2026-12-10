namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// When each arrival of an open-model phase is due: the rate follows the shape, and arrival k is due when k arrivals'
/// worth of rate has passed. A ramp from 0 to r over d gives r × t² / 2d by time t; a held rate r gives r × t.
/// </summary>
internal sealed class ArrivalSchedule
{
    private readonly LoadCurve.Segment[] _segments;
    private readonly double[] _arrivalsBefore;

    public ArrivalSchedule(LoadCurve curve)
    {
        _segments = [.. curve.Segments];
        _arrivalsBefore = new double[_segments.Length];
        for (var i = 1; i < _segments.Length; i++) _arrivalsBefore[i] = _arrivalsBefore[i - 1] + _segments[i - 1].Arrivals;
    }

    /// <summary>
    /// Seconds from the start of the window at which arrival <paramref name="arrival"/> (from 0) is due; infinity when
    /// the shape ends first.
    /// </summary>
    public double DueSeconds(long arrival)
    {
        for (var i = 0; i < _segments.Length; i++)
        {
            var inSegment = arrival - _arrivalsBefore[i];
            // Stryker disable once Equality : an arrival exactly at a stage's end is due at the same time in the next stage, or at the window's end, which is outside it.
            if (inSegment < _segments[i].Arrivals) return _segments[i].Start + _segments[i].SecondsFor(inSegment);
        }
        return double.PositiveInfinity;
    }
}
