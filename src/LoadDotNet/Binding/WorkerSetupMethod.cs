using System.Reflection;
using System.Runtime.CompilerServices;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Binding;

/// <summary>
/// The [WorkerSetup] method of a benchmark class: what it must look like, checked on the host before the run and again
/// in the benchmark process, and the workload that calls it there.
/// </summary>
internal static class WorkerSetupMethod
{
    private const BindingFlags DeclaredMethods =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly Type[] ReturnTypes = [typeof(void), typeof(Task), typeof(ValueTask)];

    /// <summary>Why the class's [WorkerSetup] cannot run, in the attribute's terms; empty when it can, or has none.</summary>
    /// <param name="type">The benchmark class, or BenchmarkDotNet's runnable built on it.</param>
    public static IEnumerable<string> Problems(Type type)
    {
        var methods = Find(type);
        if (methods.Length > 1)
            return [$"has more than one [WorkerSetup] method ({string.Join(", ", methods.Select(method => method.Name))}); a class has one."];
        return methods.Where(method => !CanRun(method)).Select(method =>
            $"has a [WorkerSetup] method, {method.Name}, that cannot run: it must be public, not static and not generic, take no parameters, and return Task, ValueTask or void (not async void, which cannot be waited for).");
    }

    /// <summary>The workload that calls the [WorkerSetup] method on the runnable; null when its class has none.</summary>
    /// <param name="runnable">BenchmarkDotNet's runnable, whose class has passed <see cref="Problems"/>.</param>
    public static Workload? Bind(object runnable)
    {
        if (Find(runnable.GetType()) is not [var method]) return null;
        if (method.ReturnType == typeof(void)) return new Workload.Sync(method.CreateDelegate<Action>(runnable));
        if (method.ReturnType == typeof(ValueTask)) return new Workload.Async(method.CreateDelegate<Func<ValueTask>>(runnable));
        var call = method.CreateDelegate<Func<Task>>(runnable);
        return new Workload.Async(() => new ValueTask(call()));
    }

    /// <summary>
    /// The marked methods of the class and the classes it derives from, private ones included. A method and its overrides
    /// are one method, marked when any of them is; what is checked and called is its most derived override, the one a
    /// call runs.
    /// </summary>
    private static MethodInfo[] Find(Type type) =>
        Hierarchy(type)
            .SelectMany(declaring => declaring.GetMethods(DeclaredMethods))
            .GroupBy(method => (method.GetBaseDefinition().Module, method.GetBaseDefinition().MetadataToken))
            .Where(overrides => overrides.Any(method => method.IsDefined(typeof(WorkerSetupAttribute), inherit: false)))
            .Select(overrides => overrides.First())
            .ToArray();

    private static IEnumerable<Type> Hierarchy(Type type)
    {
        for (var declaring = type; declaring is not null; declaring = declaring.BaseType) yield return declaring;
    }

    /// <summary>An async void method returns at its first await, before its setup is done, so it cannot be waited for.</summary>
    private static bool CanRun(MethodInfo method) =>
        method is { IsPublic: true, IsStatic: false, IsGenericMethodDefinition: false }
        && method.GetParameters().Length == 0
        && ReturnTypes.Contains(method.ReturnType)
        && !(method.ReturnType == typeof(void) && method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false));
}
