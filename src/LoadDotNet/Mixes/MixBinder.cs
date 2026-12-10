using LoadDotNet.Binding;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Mixes;

/// <summary>Turns the [User] methods on BenchmarkDotNet's generated instance, which inherits the user's class, into a <see cref="Mix"/>.</summary>
internal static class MixBinder
{
    /// <summary>The mix; call only once <see cref="MixUsers.Problems(Type, Func{System.Reflection.MethodInfo}, bool)"/> found none.</summary>
    public static Mix Bind(object runnable) => new(
    [
        .. MixUsers.Of(runnable.GetType()).Select(user => new UserType(user.Method.Name, user.Share, WorkloadBinder.Bind(runnable, user.Method) switch
        {
            Workload.Async visit => visit.Call,
            _ => throw new NotSupportedException($"The [User] method {user.Method.Name} does not return Task or ValueTask."),
        })),
    ]);
}
