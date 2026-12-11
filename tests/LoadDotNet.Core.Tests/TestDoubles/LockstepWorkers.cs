using System.Collections.Concurrent;
using LoadDotNet.Core.Running;
using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Core.Tests.TestDoubles;

/// <summary>
/// Runs a worker shape in steps and records the steps each worker called in. Only worker 0 moves the clock, one step
/// per call, and only once every worker expected in the current step has called in it and every worker expected later
/// has set the timer it waits for its turn with, so no worker is outrun or wakes a step late, however slow the machine.
/// The other workers' calls take no clock time, but each lasts until the clock moves. A worker that never comes is
/// given up on after 30 s.
/// </summary>
/// <param name="time">The clock; it stands still between steps.</param>
/// <param name="step">How far each step moves the clock.</param>
/// <param name="expected">Which workers should call in a step, by its index from 0.</param>
internal sealed class LockstepWorkers(ManualTime time, TimeSpan step, Func<int, bool[]> expected)
{
    private readonly ConcurrentDictionary<(int Worker, int Step), byte> _calls = new();
    private readonly object _moved = new();
    private long _origin = -1;
    private int _steps;

    /// <summary>Runs the shape, with as many workers as its peak, and returns each (worker, step) a call was made in.</summary>
    public IReadOnlySet<(int Worker, int Step)> Run(LoadShape shape)
    {
        _steps = (int)Math.Round(shape.Duration / step);
        new LoadPhase(new Workload.Sync(Call), new LoadProfile((int)shape.Peak, shape), time).Run(TestContext.Current.CancellationToken);
        return _calls.Keys.ToHashSet();
    }

    private void Call()
    {
        var worker = WorkerState.Current!.Index;
        var now = time.GetTimestamp();
        // The clock stands still until worker 0 moves it, so every first call is made at the start of the window.
        Interlocked.CompareExchange(ref _origin, now, -1);
        var at = (int)((now - Interlocked.Read(ref _origin)) / (step.TotalSeconds * time.TimestampFrequency));
        _calls.TryAdd((worker, at), 0);
        Wake();
        if (worker != 0)
        {
            // One call per step: the next one is asked for only once the clock has moved, so it is never decided in one
            // step and made in the next.
            WaitUntil(() => time.GetTimestamp() != now);
            return;
        }
        // A worker that never comes is moved past rather than waited for: the run still ends, and the steps it called
        // in show what went wrong.
        var due = expected(at);
        var later = Enumerable.Range(0, due.Length).Count(other => !due[other] && Enumerable.Range(at + 1, Math.Max(_steps - at - 1, 0)).Any(next => expected(next)[other]));
        WaitUntil(() => time.PendingTimers >= later && Enumerable.Range(0, due.Length).All(other => !due[other] || _calls.ContainsKey((other, at))));
        time.Advance(step);
        Wake();
    }

    private void Wake()
    {
        lock (_moved) Monitor.PulseAll(_moved);
    }

    /// <summary>
    /// Blocks rather than spins, so the waiting workers leave the CPU to the ones they wait for even when other test runs
    /// share it. A call or a clock move wakes it; it also looks again every millisecond, as setting a timer wakes no one.
    /// Gives up after 30 s.
    /// </summary>
    private void WaitUntil(Func<bool> done)
    {
        var giveUp = Environment.TickCount64 + 30_000;
        lock (_moved)
        {
            while (!done() && Environment.TickCount64 < giveUp) Monitor.Wait(_moved, millisecondsTimeout: 1);
        }
    }
}
