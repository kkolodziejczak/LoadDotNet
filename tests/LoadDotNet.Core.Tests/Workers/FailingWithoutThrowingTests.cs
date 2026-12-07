using System.Collections.Concurrent;
using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Workers;

/// <summary>A call that reports its own failure through its worker's state instead of throwing.</summary>
public class FailingWithoutThrowingTests
{
    private static readonly TimeSpan HundredMicroseconds = TimeSpan.FromTicks(1_000);
    private readonly ManualTime _time = new();

    [Fact]
    public void A_call_that_fails_itself_counts_as_an_error_with_its_reason_and_is_not_timed()
    {
        var calls = 0L;

        var result = Run(new Workload.Sync(() =>
        {
            _time.Advance(HundredMicroseconds);
            if (++calls % 4 == 0) WorkerState.Current!.Fail("HTTP 503");
        }));

        Assert.Equal(calls / 4, result.Errors);
        Assert.Equal([new ErrorCount("HTTP 503", result.Errors)], result.ErrorReasons);
        Assert.Equal(result.Operations - result.Errors, result.LatencyNanoseconds.Count);
    }

    [Fact]
    public void An_async_call_can_fail_itself_after_it_awaited()
    {
        var calls = 0L;

        var result = Run(new Workload.Async(async () =>
        {
            await Task.Yield();
            _time.Advance(HundredMicroseconds);
            if (Interlocked.Increment(ref calls) % 4 == 0) WorkerState.Current!.Fail("HTTP 503");
        }));

        Assert.Equal(calls / 4, result.Errors);
        Assert.Equal([new ErrorCount("HTTP 503", result.Errors)], result.ErrorReasons);
    }

    [Fact]
    public void The_first_reason_a_call_gives_is_the_one_counted_even_when_it_then_throws()
    {
        var result = Run(new Workload.Sync(() =>
        {
            _time.Advance(HundredMicroseconds);
            WorkerState.Current!.Fail("HTTP 503");
            WorkerState.Current.Fail("body missing");
            throw new InvalidOperationException("parse error");
        }));

        Assert.Equal([new ErrorCount("HTTP 503", result.Operations)], result.ErrorReasons);
    }

    [Fact]
    public void A_call_that_gave_a_reason_before_it_threw_is_recorded_without_reading_the_exception()
    {
        var thrown = new CountingException();

        var result = Run(new Workload.Sync(() =>
        {
            _time.Advance(HundredMicroseconds);
            WorkerState.Current!.Fail("HTTP 503");
            throw thrown;
        }));

        Assert.Equal([new ErrorCount("HTTP 503", result.Operations)], result.ErrorReasons);
        Assert.Equal(0, thrown.MessageReads);
    }

    [Fact]
    public void An_async_call_that_gave_a_reason_before_it_threw_is_recorded_without_reading_the_exception()
    {
        var thrown = new CountingException();

        var result = Run(new Workload.Async(async () =>
        {
            await Task.Yield();
            _time.Advance(HundredMicroseconds);
            WorkerState.Current!.Fail("HTTP 503");
            throw thrown;
        }));

        Assert.Equal([new ErrorCount("HTTP 503", result.Operations)], result.ErrorReasons);
        Assert.Equal(0, thrown.MessageReads);
    }

    [Fact]
    public void A_failure_belongs_to_the_call_that_gave_it_not_to_the_next_one()
    {
        var calls = 0L;

        var result = Run(new Workload.Sync(() =>
        {
            _time.Advance(HundredMicroseconds);
            if (++calls == 1) WorkerState.Current!.Fail("first call only");
        }));

        Assert.Equal(1, result.Errors);
    }

    [Fact]
    public void Each_worker_has_its_own_state_numbered_from_zero()
    {
        var states = new ConcurrentDictionary<WorkerState, int>();
        var firstCalls = new FirstCalls(3);

        // Sync workers, on threads of their own: holding a first call then blocks no thread-pool thread that other tests need.
        Run(new Workload.Sync(() =>
        {
            var state = WorkerState.Current!;
            states[state] = state.Index;
            firstCalls.Arrive(state);
            _time.Advance(HundredMicroseconds);
        }), workers: 3);

        Assert.Equal([0, 1, 2], states.Values.Order());
    }

    [Fact]
    public void Outside_a_worker_there_is_no_state() =>
        Assert.Null(WorkerState.Current);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_failure_needs_a_reason(string reason)
    {
        var refused = 0L;

        Run(new Workload.Sync(() =>
        {
            _time.Advance(HundredMicroseconds);
            try
            {
                WorkerState.Current!.Fail(reason);
            }
            catch (ArgumentException)
            {
                refused++;
            }
        }));

        Assert.Equal(10_000, refused);
    }

    private LoadPhaseResult Run(Workload workload, int workers = 1) =>
        new LoadPhase(workload, new LoadProfile(workers, TimeSpan.FromSeconds(1)), _time).Run(TestContext.Current.CancellationToken);
}
