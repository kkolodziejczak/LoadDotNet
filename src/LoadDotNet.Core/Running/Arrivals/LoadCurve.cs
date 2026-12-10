namespace LoadDotNet.Core.Running.Arrivals;

/// <summary>A shape as time: each stage is a straight segment of the level, in seconds from the start of the window.</summary>
internal sealed class LoadCurve
{
    private readonly Segment[] _segments;

    public LoadCurve(LoadShape shape)
    {
        // Summed as TimeSpans, which are exact, then converted: seconds summed as doubles drift, and a boundary a hair
        // late would keep a worker on past the end of its ramp down.
        var start = TimeSpan.Zero;
        var level = shape.From;
        _segments = new Segment[shape.Stages.Count];
        for (var i = 0; i < _segments.Length; i++)
        {
            var stage = shape.Stages[i];
            _segments[i] = new Segment(start.TotalSeconds, (start + stage.Duration).TotalSeconds, level, stage.Target);
            start += stage.Duration;
            level = stage.Target;
        }
    }

    public IReadOnlyList<Segment> Segments => _segments;

    /// <summary>
    /// The spans throughput is measured over: the stages that hold a level above zero, or the whole window when none
    /// does, since a ramp, a spike or a pause says nothing about the load the code under test can carry.
    /// </summary>
    public (double Start, double End)[] SteadySpans()
    {
        var holds = _segments.Where(segment => segment.From == segment.To && segment.To > 0).Select(segment => (segment.Start, segment.End)).ToArray();
        return holds.Length > 0 ? holds : [(0, _segments[^1].End)];
    }

    /// <summary>
    /// The first time, at or after <paramref name="seconds"/>, at which closed-model worker <paramref name="worker"/>
    /// works; null when it never does again. Worker i works while the level is above i: on a ramp up it starts as the
    /// level reaches i, so worker i of n starts at i/n of a ramp from 0; on a ramp down it stops as the level falls to i.
    /// </summary>
    public double? WorkerTurn(int worker, double seconds)
    {
        foreach (var segment in _segments)
        {
            // Stryker disable once Equality : the level is continuous, so at a stage's end the next stage gives the same turn.
            if (segment.End <= seconds) continue;
            if (segment.TurnOf(worker, Math.Max(seconds, segment.Start)) is { } turn) return turn;
        }
        return null;
    }

    /// <summary>One stage: the level goes from <see cref="From"/> at <see cref="Start"/> to <see cref="To"/> at <see cref="End"/>.</summary>
    internal readonly record struct Segment(double Start, double End, double From, double To)
    {
        private double Seconds => End - Start;

        /// <summary>The first time from <paramref name="at"/>, inside this segment, at which worker <paramref name="worker"/> works.</summary>
        // Stryker disable once Equality : a hold gives the same turn either way, from at or none.
        public double? TurnOf(int worker, double at) => To > From ? RisingTurnOf(worker, at) : FallingTurnOf(worker, at);

        /// <summary>
        /// On a ramp up the worker starts as the level reaches its index; a ramp that starts above the index reaches it
        /// before <see cref="Start"/>, so the worker works from <paramref name="at"/>.
        /// </summary>
        // Stryker disable once Equality,Conditional : a ramp that never passes the index would give a time at or after its end, where the cursor asks again and the next stage decides.
        private double? RisingTurnOf(int worker, double at) =>
            To > worker ? Math.Max(at, Start + ((worker - From) / (To - From) * Seconds)) : null;

        /// <summary>
        /// On a hold or a ramp down the worker works until the level falls to its index. A level that never falls to it
        /// leaves after the end (infinity for a hold above the index); one that starts at or below it leaves at or
        /// before the start (minus infinity, or NaN, for a hold at or below it), so the worker does not work at all.
        /// </summary>
        private double? FallingTurnOf(int worker, double at)
        {
            var leaves = Start + ((From - worker) / (From - To) * Seconds);
            // Stryker disable once Equality : the leave time is computed in floating point, so whether it lands exactly on the clock tick a worker asks at is not a behaviour.
            return at < leaves ? at : null;
        }

        /// <summary>Arrivals due in this segment: the area under its rate.</summary>
        public double Arrivals => (From + To) / 2 * Seconds;

        /// <summary>
        /// Seconds after <see cref="Start"/> at which <paramref name="arrivals"/> have arrived in this segment, from 0 to
        /// <see cref="Arrivals"/>. With a rate r0 to r1 over d, arrivals by x are r0 x + (r1 - r0) x² / 2d; solved in a
        /// form that stays exact when the rate starts at 0 or does not change.
        /// </summary>
        public double SecondsFor(double arrivals)
        {
            if (arrivals <= 0) return 0;
            var slope = (To - From) / Seconds;
            return 2 * arrivals / (From + Math.Sqrt((From * From) + (2 * slope * arrivals)));
        }
    }
}
