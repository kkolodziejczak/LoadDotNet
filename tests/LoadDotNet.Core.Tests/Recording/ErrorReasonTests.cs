using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Recording;

/// <summary>Why calls failed, as a phase result reports it.</summary>
public class ErrorReasonTests
{
    private const int ErrorTallyHolds = 64;
    private static readonly TimeSpan HundredMicroseconds = TimeSpan.FromTicks(1_000);
    private readonly ManualTime _time = new();

    [Fact]
    public void A_thrown_exception_is_reported_by_its_type_and_message()
    {
        var result = Run(new Calls(_time).Failing(every: 4, HundredMicroseconds), workers: 3);

        Assert.Equal([new ErrorCount("InvalidOperationException: planned failure", result.Errors)], result.ErrorReasons);
    }

    [Fact]
    public void An_exception_awaited_from_an_async_call_is_reported_by_its_type_and_message()
    {
        var result = Run(new Calls(_time).FailingAsync(every: 4, HundredMicroseconds), workers: 3);

        Assert.Equal([new ErrorCount("InvalidOperationException: planned failure", result.Errors)], result.ErrorReasons);
    }

    [Fact]
    public void Reasons_are_listed_most_common_first_across_all_workers()
    {
        var calls = 0L;
        var result = Run(Throwing(() => (Interlocked.Increment(ref calls) % 4) switch
        {
            0 => new TimeoutException("too slow"),
            1 => new InvalidOperationException("broken"),
            2 => new TimeoutException("too slow"),
            _ => null,
        }), workers: 2);

        Assert.Equal(["TimeoutException: too slow", "InvalidOperationException: broken"], result.ErrorReasons.Select(reason => reason.Reason));
        Assert.Equal(result.Errors, result.ErrorReasons.Sum(reason => reason.Count));
        Assert.InRange(result.ErrorReasons[0].Count, (2 * result.ErrorReasons[1].Count) - 2, (2 * result.ErrorReasons[1].Count) + 2);
    }

    [Fact]
    public void A_reason_is_one_line_however_its_message_is_laid_out()
    {
        var result = Run(Throwing(() => new InvalidOperationException("first line\r\n  second\tline  ")));

        Assert.Equal("InvalidOperationException: first line second line", Assert.Single(result.ErrorReasons).Reason);
    }

    [Fact]
    public void A_long_reason_is_cut_to_two_hundred_characters()
    {
        var result = Run(Throwing(() => new InvalidOperationException(new string('x', 500))));

        var reason = Assert.Single(result.ErrorReasons).Reason;
        Assert.Equal(200, reason.Length);
        Assert.EndsWith("x…", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_worker_holds_up_to_sixty_four_reasons_and_still_counts_every_error()
    {
        var calls = 0L;
        var result = Run(Throwing(() => new InvalidOperationException($"order {++calls}")));

        Assert.Equal(64, result.ErrorReasons.Count);
        Assert.Equal(result.Operations, result.Errors);
        Assert.Equal(64, result.ErrorReasons.Sum(reason => reason.Count));
    }

    [Fact]
    public void A_reason_that_keeps_coming_is_listed_first_however_many_others_came_before_it()
    {
        var calls = 0L;
        var result = Run(Throwing(() => new InvalidOperationException(++calls <= 100 ? $"order {calls}" : "busy")));

        Assert.Equal(new ErrorCount("InvalidOperationException: busy", 9_900, AtLeast: true), result.ErrorReasons[0]);
        Assert.Equal(10_000, result.Errors);
    }

    [Fact]
    public void A_reason_that_comes_between_ever_new_ones_keeps_its_exact_count()
    {
        var calls = 0L;
        var result = Run(Throwing(() => new InvalidOperationException(++calls % 2 == 0 ? "busy" : $"order {calls}")));

        Assert.Equal(new ErrorCount("InvalidOperationException: busy", 5_000, AtLeast: true), result.ErrorReasons[0]);
        Assert.True(result.ErrorReasons.Sum(reason => reason.Count) <= result.Errors);
    }

    [Fact]
    public void Reasons_that_differ_only_in_white_space_are_counted_as_one()
    {
        var calls = 0L;
        var result = Run(Throwing(() => new InvalidOperationException(++calls % 2 == 0 ? "service  busy" : "service\nbusy ")));

        Assert.Equal([new ErrorCount("InvalidOperationException: service busy", 10_000)], result.ErrorReasons);
    }

    [Theory]
    [InlineData(" leading")]
    [InlineData("trailing ")]
    [InlineData("tab\there")]
    [InlineData("two  spaces")]
    [InlineData("line\r\nbreak")]
    public void A_given_reason_is_laid_out_on_one_line(string reason)
    {
        var result = Run(new Workload.Sync(() =>
        {
            _time.Advance(HundredMicroseconds);
            WorkerState.Current!.Fail(reason);
        }));

        Assert.Equal(string.Join(' ', reason.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), Assert.Single(result.ErrorReasons).Reason);
    }

    [Fact]
    public void A_reason_of_two_hundred_characters_is_kept_whole()
    {
        var reason = new string('x', 200);

        var result = Run(new Workload.Sync(() =>
        {
            _time.Advance(HundredMicroseconds);
            WorkerState.Current!.Fail(reason);
        }));

        Assert.Equal(reason, Assert.Single(result.ErrorReasons).Reason);
    }

    [Fact]
    public void A_long_reason_is_never_cut_in_half_a_character()
    {
        const string prefix = "InvalidOperationException: ";
        var beforeTheCut = new string('x', 198 - prefix.Length);

        var result = Run(Throwing(() => new InvalidOperationException($"{beforeTheCut}😀{new string('y', 100)}")));

        Assert.Equal($"{prefix}{beforeTheCut}…", Assert.Single(result.ErrorReasons).Reason);
    }

    [Fact]
    public void An_exception_whose_message_cannot_be_read_is_reported_by_its_type()
    {
        var result = Run(Throwing(() => new UnreadableException()));

        Assert.Equal([new ErrorCount(nameof(UnreadableException), 10_000)], result.ErrorReasons);
    }

    [Fact]
    public void A_result_without_errors_lists_no_reasons()
    {
        var result = Run(new Calls(_time).Taking(HundredMicroseconds));

        Assert.Empty(result.ErrorReasons);
    }

    [Fact]
    public void Once_a_worker_saw_more_reasons_than_it_holds_every_count_is_a_lower_bound()
    {
        var calls = 0L;
        var result = Run(Throwing(() => new InvalidOperationException($"order {++calls}")));

        Assert.All(result.ErrorReasons, reason => Assert.True(reason.AtLeast));
    }

    [Fact]
    public void One_worker_that_saw_more_reasons_than_it_holds_makes_every_count_a_lower_bound()
    {
        var reasonsGiven = 0;
        using var moreThanHeld = new ManualResetEventSlim();

        // Worker 0 gives 65 different reasons without moving the clock; worker 1 waits for them, then fills the window.
        var result = Run(new Workload.Sync(() =>
        {
            var state = WorkerState.Current!;
            if (state.Index == 0)
            {
                var given = ++reasonsGiven;
                if (given == ErrorTallyHolds + 1) moreThanHeld.Set();
                state.Fail(given <= ErrorTallyHolds + 1 ? $"order {given}" : "steady");
                return;
            }
            moreThanHeld.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            _time.Advance(HundredMicroseconds);
            state.Fail("steady");
        }), workers: 2);

        Assert.True(moreThanHeld.IsSet);
        Assert.Contains(result.ErrorReasons, reason => reason.Reason == "steady");
        Assert.All(result.ErrorReasons, reason => Assert.True(reason.AtLeast));
    }

    [Fact]
    public void Counts_are_exact_while_no_worker_saw_more_reasons_than_it_holds()
    {
        var calls = 0L;
        var result = Run(Throwing(() => new InvalidOperationException($"order {Interlocked.Increment(ref calls) % 64}")), workers: 2);

        Assert.Equal(64, result.ErrorReasons.Count);
        Assert.All(result.ErrorReasons, reason => Assert.False(reason.AtLeast));
        Assert.Equal(result.Errors, result.ErrorReasons.Sum(reason => reason.Count));
    }

    [Fact]
    public void Control_characters_in_a_reason_read_as_spaces()
    {
        var result = Run(Throwing(() => new InvalidOperationException("red\u001B[31m bell\u0007end")));

        Assert.Equal("InvalidOperationException: red [31m bell end", Assert.Single(result.ErrorReasons).Reason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Recording_a_huge_reason_costs_no_more_than_the_part_that_is_kept(bool thrown)
    {
        var huge = string.Concat(Enumerable.Repeat("word ", 20_000));
        var exception = new InvalidOperationException(huge);
        var lastStarted = -1L;
        var mostBetweenCalls = 0L;
        var calls = 0;

        // A sync worker runs on a thread of its own: what that thread allocates from one call to the next is the call
        // and its recording; the call itself, a prebuilt reason or exception, allocates next to nothing.
        new LoadPhase(new Workload.Sync(() =>
        {
            var started = GC.GetAllocatedBytesForCurrentThread();
            if (lastStarted >= 0) mostBetweenCalls = Math.Max(mostBetweenCalls, started - lastStarted);
            lastStarted = started;
            calls++;
            _time.Advance(HundredMicroseconds);
            if (thrown) throw exception;
            WorkerState.Current!.Fail(huge);
        }), new LoadProfile(1, TimeSpan.FromMilliseconds(10)), _time).Run(TestContext.Current.CancellationToken);

        Assert.True(calls > 2, $"{calls} calls");
        Assert.InRange(mostBetweenCalls, 0, 16 * 1024);
    }

    [Fact]
    public void A_huge_reason_is_cut_like_a_long_one()
    {
        var result = Run(Throwing(() => new InvalidOperationException(new string('x', 100_000))));

        var reason = Assert.Single(result.ErrorReasons).Reason;
        Assert.Equal(200, reason.Length);
        Assert.EndsWith("x…", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_reason_of_eight_hundred_characters_is_read_whole()
    {
        const string text = "late text";
        var reason = $"{new string(' ', 800 - text.Length)}{text}";

        var result = Run(new Workload.Sync(() =>
        {
            _time.Advance(HundredMicroseconds);
            WorkerState.Current!.Fail(reason);
        }));

        Assert.Equal(text, Assert.Single(result.ErrorReasons).Reason);
    }

    [Fact]
    public void A_reason_whose_text_starts_after_much_white_space_is_still_marked_as_cut()
    {
        var reason = $"{new string(' ', 5_000)}late text";

        var result = Run(new Workload.Sync(() =>
        {
            _time.Advance(HundredMicroseconds);
            WorkerState.Current!.Fail(reason);
        }));

        Assert.EndsWith("…", Assert.Single(result.ErrorReasons).Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_lower_bound_reads_as_at_least()
    {
        Assert.Equal("≥ 2,500 × TimeoutException: too slow", new ErrorCount("TimeoutException: too slow", 2_500, AtLeast: true).ToString());
    }

    [Fact]
    public void A_count_reads_count_first()
    {
        Assert.Equal("2,500 × TimeoutException: too slow", new ErrorCount("TimeoutException: too slow", 2_500).ToString());
    }

    private sealed class UnreadableException : Exception
    {
        public override string Message => throw new InvalidOperationException("no message");
    }

    /// <summary>Each call takes 100 µs, then throws what <paramref name="failure"/> returns, unless it returns null.</summary>
    private Workload.Sync Throwing(Func<Exception?> failure) => new(() =>
    {
        _time.Advance(HundredMicroseconds);
        if (failure() is { } exception) throw exception;
    });

    private LoadPhaseResult Run(Workload workload, int workers = 1) =>
        new LoadPhase(workload, new LoadProfile(workers, TimeSpan.FromSeconds(1)), _time).Run(TestContext.Current.CancellationToken);
}
