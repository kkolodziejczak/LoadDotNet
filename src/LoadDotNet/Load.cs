#pragma warning disable RS0030 // SPIKE
using LoadDotNet.Core.Workers;

namespace LoadDotNet;

/// <summary>What a call under load can tell LoadDotNet about itself.</summary>
public static class Load
{
    /// <summary>
    /// Marks the call under load as failed without throwing, for an answer that is not an exception, such as an HTTP
    /// error status. The call counts as an error with this reason and is not timed, as if it had thrown, but it runs on
    /// to its end. The first reason a call gives is the one counted, even if it then throws. Call it from the call
    /// itself: a reason given by work the call started and left running is counted against the worker's next call.
    /// </summary>
    /// <param name="reason">
    /// Why the call failed, such as "HTTP 503"; some text, not only white space or control characters. The summary and
    /// the log group errors by it.
    /// </param>
    /// <example>
    /// <code>
    /// [Benchmark]
    /// public async Task GetOrder()
    /// {
    ///     using var response = await client.GetAsync("/orders/42");
    ///     if (!response.IsSuccessStatusCode) Load.Fail($"HTTP {(int)response.StatusCode}");
    /// }
    /// </code>
    /// </example>
    /// <exception cref="ArgumentException">The reason has no text: it is empty, white space or control characters.</exception>
    /// <exception cref="InvalidOperationException">
    /// Called outside a load test's worker, such as in a micro-benchmark job, where a failed call can only be reported by
    /// throwing; the message starts with the reason.
    /// </exception>
    // SPIKE: a timed step of a visit, and an untimed pause.
    public static Task Step(string name, Func<Task> step) => Spike.Mix.Step(name, step);

    public static Task Pause(double seconds, double to) => Task.Delay(TimeSpan.FromSeconds(seconds + (Random.Shared.NextDouble() * (to - seconds))));

    public static void Fail(string reason)
    {
        if (!WorkerState.TryFailCurrent(reason))
            throw new InvalidOperationException(
                $"{reason} (Load.Fail was called outside a load test's worker, where a failed call can only be reported by throwing.)");
    }
}
