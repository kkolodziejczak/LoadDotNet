using System.Collections.Immutable;

namespace LoadDotNet.Core.Running;

/// <summary>
/// How the load changes over a phase: a level to start from, then stages, each moving the level in a straight line to
/// its target. With <see cref="Workers"/> the level is how many workers call back to back (the closed model); with
/// <see cref="Rate"/> it is how many calls arrive per second (the open model). Immutable: each stage returns a new shape.
/// </summary>
/// <example>
/// <code>
/// LoadShape.Rate().RampTo(100, TimeSpan.FromSeconds(30)).Hold(TimeSpan.FromSeconds(60))
///     .RampTo(500, TimeSpan.FromSeconds(10)).RampTo(0, TimeSpan.FromSeconds(30));
/// </code>
/// </example>
public sealed class LoadShape
{
    /// <summary>The highest rate: beyond it a single pacer thread cannot keep time.</summary>
    public const double MaxRate = 10_000_000;

    /// <summary>The most workers a shape reaches.</summary>
    public const int MaxWorkers = 100_000;

    private LoadShape(bool isOpen, double from, ImmutableArray<LoadStage> stages, TimeSpan duration)
    {
        IsOpen = isOpen;
        From = from;
        Stages = stages;
        Duration = duration;
    }

    /// <summary>Whether the level is a rate of arrivals (open model) rather than a number of workers (closed model).</summary>
    public bool IsOpen { get; }

    /// <summary>The level at the start of the phase.</summary>
    public double From { get; }

    /// <summary>The stages, in order.</summary>
    public IReadOnlyList<LoadStage> Stages { get; }

    /// <summary>How long the stages take together: the phase's window.</summary>
    public TimeSpan Duration { get; }

    /// <summary>The highest level the shape reaches.</summary>
    public double Peak => Stages.Aggregate(From, (peak, stage) => Math.Max(peak, stage.Target));

    /// <summary>
    /// The first level above zero: the start, else the first stage's target. The warmup holds it, so the code under
    /// test gets warm without a spike before the measurement.
    /// </summary>
    public double FirstLevel => From > 0 ? From : Stages.Select(stage => stage.Target).FirstOrDefault(target => target > 0);

    /// <summary>A closed-model shape: the level is how many workers call back to back.</summary>
    /// <param name="from">Workers at the start; from 0, the default, to <see cref="MaxWorkers"/>.</param>
    public static LoadShape Workers(int from = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(from, MaxWorkers);
        return new LoadShape(isOpen: false, from, [], TimeSpan.Zero);
    }

    /// <summary>An open-model shape: the level is how many calls arrive per second.</summary>
    /// <param name="from">Calls per second at the start; from 0, the default, to <see cref="MaxRate"/>.</param>
    public static LoadShape Rate(double from = 0) => new(isOpen: true, CheckedRate(from, nameof(from)), [], TimeSpan.Zero);

    /// <summary>Moves the level in a straight line to <paramref name="target"/> over <paramref name="over"/>.</summary>
    /// <param name="target">The level at the end: workers from 0 to <see cref="MaxWorkers"/>, or calls per second from 0 to <see cref="MaxRate"/>.</param>
    /// <param name="over">How long the stage takes; longer than zero, and the shape at most <see cref="TimeSpan.MaxValue"/> in all.</param>
    public LoadShape RampTo(double target, TimeSpan over) =>
        With(new LoadStage(over, IsOpen ? CheckedRate(target, nameof(target)) : CheckedWorkers(target, nameof(target))), nameof(over));

    /// <summary>Keeps the level where the last stage left it for <paramref name="duration"/>.</summary>
    /// <param name="duration">How long; longer than zero, and the shape at most <see cref="TimeSpan.MaxValue"/> in all.</param>
    public LoadShape Hold(TimeSpan duration) => With(new LoadStage(duration, Level), nameof(duration));

    /// <summary>The level the last stage ends at.</summary>
    private double Level => Stages.Count == 0 ? From : Stages[^1].Target;

    private LoadShape With(LoadStage stage, string parameter) =>
        stage.Duration <= TimeSpan.MaxValue - Duration
            ? new(IsOpen, From, [.. Stages, stage], Duration + stage.Duration)
            : throw new ArgumentOutOfRangeException(parameter, stage.Duration, "A shape lasts at most TimeSpan.MaxValue in all.");

    private static double CheckedRate(double rate, string parameter) =>
        rate is >= 0 and <= MaxRate ? rate : throw new ArgumentOutOfRangeException(parameter, rate, "A rate is from 0 to MaxRate calls per second.");

    private static double CheckedWorkers(double workers, string parameter) =>
        workers is >= 0 and <= MaxWorkers && workers == Math.Floor(workers)
            ? workers
            : throw new ArgumentOutOfRangeException(parameter, workers, "Workers are a whole number from 0 to MaxWorkers.");
}
