namespace LoadDotNet.Core.Running;

/// <summary>The measured window in clock ticks: calls start at or after <see cref="Start"/> and before <see cref="End"/>.</summary>
internal readonly record struct Window(long Start, long End)
{
    public static Window Opening(long now, TimeSpan duration, long ticksPerSecond) =>
        new(now, now + (long)(duration.TotalSeconds * ticksPerSecond));
}
