using System.Globalization;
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
    public static void Fail(string reason)
    {
        if (!WorkerState.TryFailCurrent(reason))
            throw new InvalidOperationException(
                $"{reason} (Load.Fail was called outside a load test's worker, where a failed call can only be reported by throwing.)");
    }

    /// <summary>
    /// Runs one step of the call, such as one request of a visit, and times it on its own: the steps table after the
    /// summary shows each step apart from the call, and the time between steps, such as a <see cref="Pause"/>, counts
    /// for none of them. A step fails, and is counted, not timed, when it throws or when <see cref="Fail"/> is called
    /// inside it, as do the steps around it, but not steps running beside it; the call fails with it, even when it
    /// catches what the step threw. Steps with the same name are counted together. Outside a load test's worker, as in a
    /// micro-benchmark job, the step just runs.
    /// </summary>
    /// <typeparam name="T">What the step returns.</typeparam>
    /// <param name="name">
    /// How the steps table names the step, such as "checkout"; some text. A worker takes up to 100 names; a step with one
    /// more fails its call and throws without running: name a step by what it does, such as "GET /orders/{id}", not by
    /// its data.
    /// </param>
    /// <param name="step">The step.</param>
    /// <returns>
    /// What the step returned; what it threw is thrown again. The exceptions below, too, are thrown when the task is
    /// awaited, not when the method is called.
    /// </returns>
    /// <example>
    /// <code>
    /// await Load.Step("checkout", async () =&gt;
    /// {
    ///     using var response = await client.PostAsync("/checkout", cart);
    ///     if (!response.IsSuccessStatusCode) Load.Fail($"HTTP {(int)response.StatusCode}");
    /// });
    /// </code>
    /// </example>
    /// <exception cref="ArgumentException">The name has no text: it is empty, white space or control characters.</exception>
    /// <exception cref="InvalidOperationException">The worker took 100 other names.</exception>
    public static Task<T> Step<T>(string name, Func<Task<T>> step) => WorkerState.Step(name, step);

    /// <inheritdoc cref="Step{T}(string, Func{Task{T}})"/>
    /// <returns>
    /// The step; what it threw is thrown again. The exceptions below, too, are thrown when the task is awaited, not when
    /// the method is called.
    /// </returns>
    public static Task Step(string name, Func<Task> step) => WorkerState.Step(name, step);

    /// <summary>
    /// Waits as a user does between steps, for a time picked at random from <paramref name="seconds"/> to
    /// <paramref name="to"/>; each worker picks from its own seeded sequence. The wait is timed as no step, but it is
    /// part of the visit: the visit's latency includes it, and a visit still pausing when the window ends is waited for
    /// like any other call. Outside a load test's worker, as in a micro-benchmark job, it returns at once: nothing there
    /// would time it.
    /// </summary>
    /// <param name="seconds">The shortest wait, in seconds: from 0 to 86,400 (one day).</param>
    /// <param name="to">The longest wait, in seconds: from <paramref name="seconds"/> to 86,400. The same for a fixed wait.</param>
    /// <exception cref="ArgumentOutOfRangeException">A wait is out of its range, or not a number.</exception>
    public static Task Pause(double seconds, double to) =>
        WorkerState.Pause(Seconds(seconds, 0, nameof(seconds)), Seconds(to, seconds, nameof(to)));

    private static TimeSpan Seconds(double seconds, double least, string parameter) =>
        seconds >= least && seconds <= MaxPauseSeconds ? TimeSpan.FromSeconds(seconds)
        : throw new ArgumentOutOfRangeException(parameter, seconds,
            string.Create(CultureInfo.InvariantCulture, $"A pause lasts from {least} to {MaxPauseSeconds:N0} seconds."));

    private const double MaxPauseSeconds = 86_400;
}
