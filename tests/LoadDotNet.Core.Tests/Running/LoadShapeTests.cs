using System.Collections.Concurrent;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Running;

/// <summary>Load over time: a shape's stages, followed by the closed and the open model, and throughput over its holds.</summary>
public class LoadShapeTests
{
    private static readonly TimeSpan HundredMicroseconds = TimeSpan.FromTicks(1_000);
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private readonly ManualTime _time = new();

    [Fact]
    public void A_shape_adds_up_its_stages()
    {
        var shape = LoadShape.Rate().RampTo(100, TimeSpan.FromSeconds(30)).Hold(TimeSpan.FromSeconds(60)).RampTo(500, TimeSpan.FromSeconds(10)).RampTo(0, TimeSpan.FromSeconds(30));

        Assert.Equal((TimeSpan.FromSeconds(130), 500, 100), (shape.Duration, shape.Peak, shape.FirstLevel));
        Assert.Equal([100, 100, 500, 0], shape.Stages.Select(stage => stage.Target));
        Assert.True(shape.IsOpen);
    }

    [Fact]
    public void Each_stage_makes_a_new_shape()
    {
        var start = LoadShape.Workers(2);

        var held = start.Hold(Second);

        Assert.Empty(start.Stages);
        Assert.Equal((2, 2), (held.Stages[0].Target, held.FirstLevel));
        Assert.False(held.IsOpen);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(LoadShape.MaxRate + 1)]
    [InlineData(double.NaN)]
    public void A_rate_is_from_0_to_the_maximum(double perSecond)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LoadShape.Rate(perSecond));
        Assert.Throws<ArgumentOutOfRangeException>(() => LoadShape.Rate().RampTo(perSecond, Second));
    }

    [Fact]
    public void The_highest_rate_and_the_most_workers_are_allowed()
    {
        Assert.Equal(LoadShape.MaxRate, LoadShape.Rate().RampTo(LoadShape.MaxRate, Second).Peak);
        Assert.Equal(LoadShape.MaxWorkers, LoadShape.Workers().RampTo(LoadShape.MaxWorkers, Second).Peak);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1.5)]
    [InlineData(LoadShape.MaxWorkers + 1)]
    public void Workers_are_a_whole_number_from_0_to_the_maximum(double workers) =>
        Assert.Contains("a whole number from 0 to MaxWorkers",
            Assert.Throws<ArgumentOutOfRangeException>(() => LoadShape.Workers().RampTo(workers, Second)).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData(-1)]
    [InlineData(LoadShape.MaxWorkers + 1)]
    public void A_worker_shape_starts_from_0_to_the_maximum(int workers) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LoadShape.Workers(workers));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_stage_lasts_longer_than_zero(double seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LoadShape.Workers(1).Hold(TimeSpan.FromSeconds(seconds)));
        Assert.Throws<ArgumentOutOfRangeException>(() => LoadShape.Workers().RampTo(1, TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void A_profile_needs_a_shape() =>
        Assert.Throws<ArgumentNullException>(() => new LoadProfile(1, (LoadShape)null!));

    [Fact]
    public void A_profile_needs_a_stage() =>
        Assert.Throws<ArgumentException>(() => new LoadProfile(1, LoadShape.Rate(10)));

    [Fact]
    public void A_closed_model_profile_has_a_worker_for_each_worker_of_the_peak() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new LoadProfile(2, LoadShape.Workers().RampTo(3, Second)));

    [Fact]
    public void The_first_level_is_the_first_one_above_zero()
    {
        Assert.Equal(40, LoadShape.Workers().Hold(Second).RampTo(40, Second).FirstLevel);
        Assert.Equal(2, LoadShape.Workers(2).RampTo(5, Second).FirstLevel);
        Assert.Equal(0, LoadShape.Rate().Hold(Second).FirstLevel);
    }

    [Fact]
    public void A_profile_says_why_it_cannot_be_made()
    {
        Assert.Contains("at least one stage", Assert.Throws<ArgumentException>(() => new LoadProfile(1, LoadShape.Rate(10))).Message, StringComparison.Ordinal);
        Assert.Contains("a worker for each worker of the shape's peak",
            Assert.Throws<ArgumentOutOfRangeException>(() => new LoadProfile(2, LoadShape.Workers().RampTo(3, Second))).Message, StringComparison.Ordinal);
        Assert.Contains("MaxQueue is for the open model",
            Assert.Throws<ArgumentException>(() => new LoadProfile(1, Second) { MaxQueue = 1 }).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_closed_model_profile_takes_the_default_queue() =>
        Assert.Equal(0, new LoadProfile(1, Second) { MaxQueue = 0 }.MaxQueue);

    [Fact]
    public void Each_worker_works_exactly_while_the_level_is_above_its_index()
    {
        // In 10 ms steps: 1 worker, a ramp to 3 (worker 1 joins at once, worker 2 halfway), a hold, a ramp back to 1
        // (worker 2 leaves halfway, worker 1 at its end), a hold, then a ramp to 2 and a hold at 2, where worker 2 stays out.
        var shape = LoadShape.Workers(1).Hold(Ms(50)).RampTo(3, Ms(100)).Hold(Ms(50)).RampTo(1, Ms(100)).Hold(Ms(50)).RampTo(2, Ms(50)).Hold(Ms(50));
        bool[] Expected(int ms) => [true, ms is >= 50 and < 300 or >= 350, ms is >= 100 and < 250];

        var worked = new LockstepWorkers(_time, step: Ms(10), step => Expected(step * 10)).Run(shape);

        Assert.All(Enumerable.Range(0, 45), step =>
            Assert.Equal(Expected(step * 10), Enumerable.Range(0, 3).Select(worker => worked.Contains((worker, step))).ToArray()));
    }

    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    [Fact]
    public void A_worker_stops_once_a_ramp_down_falls_to_its_index_and_throughput_counts_only_the_held_level()
    {
        // 1 s at one worker, a 1 s ramp down to none, then 1 s of nothing: the worker calls for 2 s, at 100 µs a call.
        var profile = new LoadProfile(1, LoadShape.Workers(1).Hold(Second).RampTo(0, Second).Hold(Second));

        var result = new LoadPhase(new Calls(_time).Taking(HundredMicroseconds), profile, _time).Run(TestContext.Current.CancellationToken);

        Assert.Equal([10_000, 10_000, 0], result.Timeline.Select(second => second.Operations));
        Assert.Equal((Second, 10_000), (result.SteadyTime, result.OperationsPerSecond(operationsPerInvoke: 1)));
    }

    [Fact]
    public void A_spike_brings_in_a_worker_only_while_the_level_is_above_its_index()
    {
        // Worker 1 joins as a 0.5 s ramp from 1 to 2 workers starts, at 1 s, and leaves as the ramp back down ends, at 2.5 s.
        var profile = new LoadProfile(2, LoadShape.Workers(1).Hold(Second).RampTo(2, TimeSpan.FromSeconds(0.5)).Hold(TimeSpan.FromSeconds(0.5))
            .RampTo(1, TimeSpan.FromSeconds(0.5)).Hold(Second));
        var starts = new ConcurrentBag<(int Worker, TimeSpan At)>();
        var origin = _time.GetTimestamp();
        var workload = new Workload.Sync(() =>
        {
            starts.Add((WorkerState.Current!.Index, _time.GetElapsedTime(origin)));
            _time.Advance(HundredMicroseconds);
        });

        new LoadPhase(workload, profile, _time).Run(TestContext.Current.CancellationToken);

        // Worker 0 moves the clock on while worker 1 wakes, so when exactly it joins is not fixed; that it calls only
        // inside the spike, and through most of it, is.
        var second = starts.Where(start => start.Worker == 1).Select(start => start.At).ToArray();
        Assert.All(second, at => Assert.InRange(at, Second, TimeSpan.FromSeconds(2.5)));
        Assert.True(second.Max() - second.Min() > Second, $"Worker 1 called from {second.Min()} to {second.Max()}.");
        Assert.Contains(starts, start => start.Worker == 0 && start.At > TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void Arrivals_follow_each_stage_of_a_rate_shape()
    {
        // 1 s at 1,000/s, then down to none over 2 s: 1,000 × 1 - 1,000 × 1² / 4 = 750 arrivals, then the last 250.
        var time = ManualTime.MovedBy("LoadDotNet pacer", TimeSpan.FromMicroseconds(10));
        var profile = new LoadProfile(2, LoadShape.Rate(1_000).Hold(Second).RampTo(0, TimeSpan.FromSeconds(2))) { MaxQueue = 4_000 };

        var result = new LoadPhase(new Calls(time).Taking(TimeSpan.Zero), profile, time).Run(TestContext.Current.CancellationToken);

        Assert.Equal([1_000, 750, 250], result.Timeline.Select(second => second.Operations));
        Assert.Equal(1_000, result.OperationsPerSecond(operationsPerInvoke: 1));
    }

    [Fact]
    public void Throughput_counts_every_held_level_and_nothing_between_them()
    {
        // 100/s, a 1 s ramp to 300/s, then 300/s: 400 calls over the 2 s held, 200 per second.
        var time = ManualTime.MovedBy("LoadDotNet pacer", TimeSpan.FromMicroseconds(10));
        var profile = new LoadProfile(2, LoadShape.Rate(100).Hold(Second).RampTo(300, Second).Hold(Second)) { MaxQueue = 4_000 };

        var result = new LoadPhase(new Calls(time).Taking(TimeSpan.Zero), profile, time).Run(TestContext.Current.CancellationToken);

        Assert.Equal([100, 200, 300], result.Timeline.Select(second => second.Operations));
        Assert.Equal((TimeSpan.FromSeconds(2), 200), (result.SteadyTime, result.OperationsPerSecond(operationsPerInvoke: 1)));
    }

    [Fact]
    public void A_shape_that_never_holds_measures_throughput_over_the_whole_window()
    {
        var time = ManualTime.MovedBy("LoadDotNet pacer", TimeSpan.FromMicroseconds(10));
        var profile = new LoadProfile(2, LoadShape.Rate().RampTo(200, Second).RampTo(0, Second)) { MaxQueue = 4_000 };

        var result = new LoadPhase(new Calls(time).Taking(TimeSpan.Zero), profile, time).Run(TestContext.Current.CancellationToken);

        Assert.Equal([100, 100], result.Timeline.Select(second => second.Operations));
        Assert.Equal((TimeSpan.FromSeconds(2), 100), (result.SteadyTime, result.OperationsPerSecond(operationsPerInvoke: 1)));
    }
}
