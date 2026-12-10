using System.Globalization;
using System.Reflection;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Mixes;

/// <summary>The [User] methods of a [LoadMix] class, and why they cannot run as a mix.</summary>
internal static class MixUsers
{
    private const BindingFlags PublicMethods = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    /// <summary>
    /// The [User] methods, in the order they are declared; BenchmarkDotNet sees only public ones. The first one's case
    /// is the mix's case.
    /// </summary>
    public static (MethodInfo Method, int Share)[] Of(Type type) =>
    [
        .. type.GetMethods(PublicMethods)
            .Select(method => (Method: method, User: method.GetCustomAttribute<UserAttribute>()))
            .Where(user => user.User is not null)
            .OrderBy(user => user.Method.MetadataToken)
            .Select(user => (user.Method, user.User!.Share)),
    ];

    /// <summary>Whether a method is one of a mix's user types.</summary>
    public static bool IsUser(MethodInfo method) => method.IsDefined(typeof(UserAttribute));

    /// <summary>
    /// Why a load case cannot run as what it is, in its own terms: a mix whose [User] methods cannot run, or a [User]
    /// method in a case that is not a mix. Empty when it can.
    /// </summary>
    /// <param name="type">The case's class.</param>
    /// <param name="method">The case's method; read only for a case that is not a mix.</param>
    /// <param name="isMix">Whether the case runs a mix.</param>
    public static IEnumerable<string> Problems(Type type, Func<MethodInfo?> method, bool isMix) =>
        isMix ? Problems(type)
        : method() is { } benchmark && IsUser(benchmark) ? ["is a [User] method, which runs only in a class with [LoadMix]."]
        : [];

    /// <summary>Why the [User] methods of a class cannot run as a mix, in the class's terms; empty when they can.</summary>
    private static IEnumerable<string> Problems(Type type)
    {
        var users = Of(type);
        if (users.Length == 0) return ["has [LoadMix] but no public [User] method to run."];
        if (users.Length > Mix.MaxUserTypes) return [string.Create(CultureInfo.InvariantCulture, $"has {users.Length:N0} [User] methods; a mix has at most {Mix.MaxUserTypes:N0}.")];
        return users.SelectMany(user => Problems(user.Method, user.Share));
    }

    private static IEnumerable<string> Problems(MethodInfo method, int share)
    {
        if (method.GetParameters().Length > 0) yield return $"has a [User] method, {method.Name}, that takes parameters; a visit takes none.";
        if (!IsAwaitable(method.ReturnType))
            yield return $"has a [User] method, {method.Name}, that returns {method.ReturnType.Name}; a visit returns Task or ValueTask, so its steps can be awaited.";
        if (share is < 1 or > UserType.MaxShare)
            yield return string.Create(CultureInfo.InvariantCulture, $"has a [User] method, {method.Name}, with Share = {share}; a share is from 1 to {UserType.MaxShare:N0}.");
    }

    private static bool IsAwaitable(Type type) =>
        type == typeof(Task) || type == typeof(ValueTask)
        || (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Task<>) || type.GetGenericTypeDefinition() == typeof(ValueTask<>)));
}
