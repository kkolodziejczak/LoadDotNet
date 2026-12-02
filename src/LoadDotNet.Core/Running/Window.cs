using LoadDotNet.Core.Running.Arrivals;

namespace LoadDotNet.Core.Running;

/// <summary>The measured window in clock ticks: calls start at or after <see cref="Start"/> and before <see cref="End"/>.</summary>
internal readonly record struct Window(long Start, long End)
{
    /// <summary>A window from <paramref name="now"/>, its length rounded to the nearest tick like every other span.</summary>
    public static Window Opening(long now, TimeSpan duration, TimeProvider time) => new(now, now + Clock.Ticks(duration, time));
}
