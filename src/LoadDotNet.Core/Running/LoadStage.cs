namespace LoadDotNet.Core.Running;

/// <summary>One stage of a <see cref="LoadShape"/>: the level moves in a straight line to <see cref="Target"/> over <see cref="Duration"/>.</summary>
public sealed record LoadStage
{
    internal LoadStage(TimeSpan duration, double target)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        Duration = duration;
        Target = target;
    }

    /// <summary>How long the stage takes.</summary>
    public TimeSpan Duration { get; }

    /// <summary>The level at the end of the stage.</summary>
    public double Target { get; }
}
