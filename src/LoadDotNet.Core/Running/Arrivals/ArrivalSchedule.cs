namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>
/// When each arrival of an open-model phase is due. With a ramp-up the rate grows linearly from 0 to the target over
/// it, so the arrivals by time t are rate × t² / (2 × ramp-up); after it they come at the target rate.
/// </summary>
internal sealed class ArrivalSchedule(double perSecond, double rampUpSeconds)
{
    private readonly double _rampUpArrivals = perSecond * rampUpSeconds / 2;

    /// <summary>Seconds from the start of the window at which arrival <paramref name="arrival"/> (from 0) is due.</summary>
    // Stryker disable once Equality : both formulas give the same time for the arrival at the end of the ramp-up.
    public double DueSeconds(long arrival) => arrival < _rampUpArrivals
        ? Math.Sqrt(2 * rampUpSeconds * arrival / perSecond)
        : rampUpSeconds + ((arrival - _rampUpArrivals) / perSecond);
}
