using System.Reflection;
using System.Reflection.Emit;
using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Binding;

/// <summary>
/// Finds the user's [Benchmark] method behind BenchmarkDotNet 0.15's generated runnable. Its <c>workloadDelegate</c>
/// field is the benchmark method itself for synchronous methods, and a lambda that calls it for awaitable ones.
/// </summary>
internal static class BenchmarkMethodLocator
{
    private const string WorkloadDelegateField = "workloadDelegate";
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static MethodInfo Find(object runnable)
    {
        var workload = WorkloadDelegate(runnable).Method;
        return IsBenchmark(workload)
            ? workload
            : CalledBenchmark(workload) ?? throw new NotSupportedException(
                $"LoadDotNet could not find the [Benchmark] method called by {runnable.GetType().Name}.{workload.Name}.");
    }

    private static Delegate WorkloadDelegate(object runnable) =>
        runnable.GetType().GetField(WorkloadDelegateField, InstanceMembers)?.GetValue(runnable) as Delegate
        ?? throw new NotSupportedException(
            $"{runnable.GetType().Name} has no '{WorkloadDelegateField}' field. LoadDotNet needs BenchmarkDotNet's generated runnable of version 0.15.");

    private static bool IsBenchmark(MethodInfo method) => method.IsDefined(typeof(BenchmarkAttribute), inherit: true);

    /// <summary>The [Benchmark] method a generated lambda calls, found from the method tokens of its call instructions.</summary>
    private static MethodInfo? CalledBenchmark(MethodInfo wrapper)
    {
        var il = wrapper.GetMethodBody()?.GetILAsByteArray() ?? [];
        return Enumerable.Range(0, Math.Max(0, il.Length - sizeof(int)))
            .Where(offset => IsCallOpCode(il[offset]))
            .Select(offset => Resolve(wrapper.Module, BitConverter.ToInt32(il, offset + 1)))
            .OfType<MethodInfo>()
            .FirstOrDefault(IsBenchmark);
    }

    private static bool IsCallOpCode(byte value) => value == OpCodes.Call.Value || value == OpCodes.Callvirt.Value;

    private static MethodBase? Resolve(Module module, int token)
    {
        try
        {
            return module.ResolveMethod(token);
        }
        catch (Exception exception) when (exception is ArgumentException or BadImageFormatException)
        {
            return null; // the byte was an operand, not an opcode
        }
    }
}
