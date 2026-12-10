using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Binding;

/// <summary>
/// Turns the benchmark method on BenchmarkDotNet's generated instance into a <see cref="Workload"/>: one
/// <see cref="DynamicMethod"/> that loads the [Arguments], calls the method directly and keeps its result alive,
/// so the JIT cannot drop the call. BenchmarkDotNet's own loop is not used: it is 2-3.5x slower under concurrency.
/// </summary>
internal static class WorkloadBinder
{
    private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static Workload Bind(object runnable)
    {
        ArgumentNullException.ThrowIfNull(runnable);
        return Bind(runnable, BenchmarkMethodLocator.Find(runnable));
    }

    /// <summary>Binds another method of the runnable, such as a [User] method of a mix.</summary>
    public static Workload Bind(object runnable, MethodInfo method)
    {
        var shape = Classify(method.ReturnType);
        var bound = new DynamicMethod($"LoadDotNet_{method.Name}", shape.IsAsync ? typeof(ValueTask) : typeof(void),
            [typeof(object)], typeof(WorkloadBinder).Module, skipVisibility: true);
        var il = bound.GetILGenerator();
        EmitCall(il, runnable.GetType(), method);
        shape.EmitResult(il, method.ReturnType);
        il.Emit(OpCodes.Ret);
        return shape.IsAsync
            ? new Workload.Async((Func<ValueTask>)bound.CreateDelegate(typeof(Func<ValueTask>), runnable))
            : new Workload.Sync((Action)bound.CreateDelegate(typeof(Action), runnable));
    }

    private static void EmitCall(ILGenerator il, Type runnableType, MethodInfo method)
    {
        if (!method.IsStatic) EmitRunnable(il, runnableType);
        foreach (var parameter in method.GetParameters()) EmitArgument(il, runnableType, parameter);
        il.Emit(method.IsStatic ? OpCodes.Call : OpCodes.Callvirt, method);
    }

    private static void EmitRunnable(ILGenerator il, Type runnableType)
    {
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, runnableType);
    }

    /// <summary>
    /// BenchmarkDotNet 0.15 keeps the value of [Arguments] parameter i in the runnable's field <c>__argField{i}</c>.
    /// A stack-only parameter cannot be a field, so it keeps the value it converts from (an array for a span, a
    /// string for a <c>ReadOnlySpan&lt;char&gt;</c>), and the conversion runs at each call, as in BenchmarkDotNet's own code.
    /// </summary>
    private static void EmitArgument(ILGenerator il, Type runnableType, ParameterInfo parameter)
    {
        var field = runnableType.GetField($"__argField{parameter.Position}", AnyMember)
            ?? throw new NotSupportedException($"BenchmarkDotNet's argument field {parameter.Position} was not found on {runnableType.Name}.");
        EmitRunnable(il, runnableType);
        if (parameter.ParameterType.IsByRef)
        {
            il.Emit(OpCodes.Ldflda, field);
            return;
        }
        il.Emit(OpCodes.Ldfld, field);
        if (field.FieldType != parameter.ParameterType) il.Emit(OpCodes.Call, ImplicitConversion(field.FieldType, parameter.ParameterType));
    }

    private static MethodInfo ImplicitConversion(Type from, Type to) =>
        new[] { to, from }
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .FirstOrDefault(method => method.Name == "op_Implicit" && method.ReturnType == to
                && method.GetParameters() is [var source] && source.ParameterType == from)
        ?? throw new NotSupportedException($"LoadDotNet cannot pass BenchmarkDotNet's {from} argument to a {to} parameter.");

    private static ReturnShape Classify(Type returnType) =>
        ReturnShape.All.FirstOrDefault(shape => shape.Matches(returnType))
        ?? throw new NotSupportedException(
            $"LoadDotNet cannot await {returnType}: use Task, Task<T>, ValueTask or ValueTask<T>. IAsyncEnumerable<T> is not supported.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void KeepAlive<T>(T value)
        where T : allows ref struct
    {
    }

    private static async ValueTask AwaitValueTask<T>(ValueTask<T> pending) => await pending.ConfigureAwait(false);

    /// <summary>How a return type is turned into the workload's result: nothing for a sync call, a ValueTask for an async one.</summary>
    private sealed record ReturnShape(Func<Type, bool> Matches, bool IsAsync, Action<ILGenerator, Type> EmitResult)
    {
        public static readonly ReturnShape[] All =
        [
            new(type => type == typeof(void), false, (_, _) => { }),
            new(type => type == typeof(Task) || IsGeneric(type, typeof(Task<>)), true,
                (il, _) => il.Emit(OpCodes.Newobj, typeof(ValueTask).GetConstructor([typeof(Task)])!)),
            new(type => type == typeof(ValueTask), true, (_, _) => { }),
            new(type => IsGeneric(type, typeof(ValueTask<>)), true,
                (il, type) => il.Emit(OpCodes.Call, Helper(nameof(AwaitValueTask)).MakeGenericMethod(type.GetGenericArguments()))),
            new(type => type.IsByRef, false, (il, type) =>
            {
                il.Emit(OpCodes.Ldobj, type.GetElementType()!);
                EmitKeepAlive(il, type.GetElementType()!);
            }),
            new(type => !IsAwaitable(type), false, EmitKeepAlive),
        ];

        private static void EmitKeepAlive(ILGenerator il, Type type) =>
            il.Emit(OpCodes.Call, Helper(nameof(KeepAlive)).MakeGenericMethod(type));

        private static MethodInfo Helper(string name) => typeof(WorkloadBinder).GetMethod(name, AnyMember)!;

        private static bool IsGeneric(Type type, Type definition) => type.IsGenericType && type.GetGenericTypeDefinition() == definition;

        private static bool IsAwaitable(Type type) =>
            type.GetMethod(nameof(Task.GetAwaiter), Type.EmptyTypes) is not null
            || type.GetInterfaces().Append(type).Any(candidate => IsGeneric(candidate, typeof(IAsyncEnumerable<>)));
    }
}
