using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Tests.TestDoubles;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.Recording;

/// <summary>Why calls failed, as a phase result reports it.</summary>
public class ErrorReasonTests
{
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
    public void A_worker_lists_up_to_sixty_four_reasons_and_still_counts_the_rest()
    {
        var calls = 0L;
        var result = Run(Throwing(() => new InvalidOperationException($"order {Interlocked.Increment(ref calls)}")));

        Assert.Equal(64, result.ErrorReasons.Count);
        Assert.Equal(result.Operations, result.Errors);
        Assert.True(result.Errors > 64);
    }

    [Fact]
    public void A_result_without_errors_lists_no_reasons()
    {
        var result = Run(new Calls(_time).Taking(HundredMicroseconds));

        Assert.Empty(result.ErrorReasons);
    }

    [Fact]
    public void A_count_reads_count_first()
    {
        Assert.Equal("2,500 × TimeoutException: too slow", new ErrorCount("TimeoutException: too slow", 2_500).ToString());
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
