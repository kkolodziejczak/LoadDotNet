#pragma warning disable RS0030 // SPIKE
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using LoadDotNet.Binding;
using LoadDotNet.Core.Recording;
using LoadDotNet.Core.Workers;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Spike;

// SPIKE: binds every [User] method of the runnable's class and picks one per call by share; records steps.
internal static class Mix
{
    private static readonly ConcurrentDictionary<(string Step, int Worker), LatencyHistogram> Steps = new();
    private static readonly ConcurrentDictionary<string, long> UserCalls = new();

    public static volatile bool Recording;

    public static (MethodInfo Method, int Share)[] Users(Type type) =>
        [.. type.GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Select(method => (Method: method, User: method.GetCustomAttribute<UserAttribute>()))
            .Where(user => user.User is not null)
            .OrderBy(user => user.Method.MetadataToken)
            .Select(user => (user.Method, user.User!.Share))];

    /// <summary>A workload that runs one user per call, picked by share; null when the class is not a mix.</summary>
    public static Workload? Bind(object runnable)
    {
        var users = Users(runnable.GetType());
        if (users.Length < 2) return null;
        var bound = users.Select(user => (Name: user.Method.Name, Call: AsAsync(WorkloadBinder.Bind(runnable, user.Method)))).ToArray();
        var picks = users.SelectMany((user, index) => Enumerable.Repeat(index, user.Share)).ToArray();
        return new Workload.Async(() =>
        {
            var user = bound[picks[Random.Shared.Next(picks.Length)]];
            if (Recording) UserCalls.AddOrUpdate(user.Name, 1, (_, count) => count + 1);
            return user.Call();
        });
    }

    private static Func<ValueTask> AsAsync(Workload workload) => workload switch
    {
        Workload.Async async => async.Call,
        Workload.Sync sync => () =>
        {
            sync.Call();
            return ValueTask.CompletedTask;
        },
        _ => throw new UnreachableException(),
    };

    public static async Task Step(string name, Func<Task> step)
    {
        var started = Stopwatch.GetTimestamp();
        await step().ConfigureAwait(false);
        if (!Recording || WorkerState.Current is not { } worker) return;
        var nanoseconds = (long)(Stopwatch.GetElapsedTime(started).Ticks * 100);
        var histogram = Steps.GetOrAdd((name, worker.Index), _ => new LatencyHistogram());
        lock (histogram) histogram.Record(nanoseconds);
    }

    public static void Reset()
    {
        Steps.Clear();
        UserCalls.Clear();
    }

    /// <summary>Step metrics as report entries: "LoadDotNet.Step.{name}.{P50|P99|Count}".</summary>
    public static IEnumerable<KeyValuePair<string, double>> Metrics()
    {
        foreach (var step in Steps.GroupBy(entry => entry.Key.Step))
        {
            var all = new LatencyHistogram();
            foreach (var entry in step) all.Add(entry.Value);
            yield return KeyValuePair.Create($"LoadDotNet.Step.{step.Key}.Count", (double)all.Count);
            yield return KeyValuePair.Create($"LoadDotNet.Step.{step.Key}.P50", (double)all.ValueAtPercentile(50));
            yield return KeyValuePair.Create($"LoadDotNet.Step.{step.Key}.P99", (double)all.ValueAtPercentile(99));
        }
        foreach (var user in UserCalls) yield return KeyValuePair.Create($"LoadDotNet.User.{user.Key}.Count", (double)user.Value);
    }

    public static string Describe() => string.Join("; ", Metrics().Select(metric =>
        $"{metric.Key} {metric.Value.ToString("N0", CultureInfo.InvariantCulture)}"));
}
