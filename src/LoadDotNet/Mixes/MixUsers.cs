using System.Globalization;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using LoadDotNet.Core.Workloads;

namespace LoadDotNet.Mixes;

/// <summary>The [User] methods of a [LoadMix] class, and why they cannot run as a mix.</summary>
internal static class MixUsers
{
    // FlattenHierarchy: the engine reads BenchmarkDotNet's generated subclass, which inherits the class's static methods too.
    private const BindingFlags PublicMethods = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;

    /// <summary>The [User] methods, in the order they are declared; BenchmarkDotNet refuses ones that are not public.</summary>
    public static (MethodInfo Method, int Share)[] Of(Type type) =>
    [
        .. type.GetMethods(PublicMethods)
            .Select(method => (Method: method, User: method.GetCustomAttribute<UserAttribute>()))
            .Where(user => user.User is not null)
            .OrderBy(user => user.Method.MetadataToken)
            .Select(user => (user.Method, user.User!.Share)),
    ];

    /// <summary>
    /// The method whose case runs the mix: the first [User] method. A class with none runs its first [Benchmark] method's
    /// case, which fails with the reason, so a mix with nothing to run is never dropped without a word.
    /// </summary>
    public static MethodInfo? CaseMethod(Type type) =>
        Of(type) is [var first, ..] ? first.Method
        : type.GetMethods(PublicMethods).Where(method => method.IsDefined(typeof(BenchmarkAttribute))).MinBy(method => method.MetadataToken);

    /// <summary>Whether a method is one of a mix's user types.</summary>
    public static bool IsUser(MethodInfo method) => method.IsDefined(typeof(UserAttribute));

    /// <summary>Whether the class is a mix: it has [LoadMix].</summary>
    public static bool IsMix(Type type) => type.IsDefined(typeof(LoadMixAttribute), inherit: true);

    /// <summary>
    /// Why a load case cannot run as what it is, in its class's terms: for a mix case, a class without [LoadMix], whose
    /// [User] methods brought the case to fail with this, or [User] methods that cannot run. Empty when it can.
    /// </summary>
    public static IEnumerable<string> Problems(Type type, bool isMix) =>
        !isMix ? []
        : !IsMix(type) ? ["has [User] methods, which run only in a class with [LoadMix]."]
        : Problems(type);

    /// <summary>Why the [User] methods of a class cannot run as a mix, in the class's terms; empty when they can.</summary>
    private static IEnumerable<string> Problems(Type type)
    {
        var users = Of(type);
        if (users.Length == 0) return ["has [LoadMix] but no [User] method to run."];
        if (users.Length > Mix.MaxUserTypes) return [string.Create(CultureInfo.InvariantCulture, $"has {users.Length:N0} [User] methods; a mix has at most {Mix.MaxUserTypes:N0}.")];
        return users.SelectMany(user => Problems(user.Method, user.Share)).Concat(TargetedHooks(type, users));
    }

    /// <summary>
    /// BenchmarkDotNet runs a hook with a Target only in its target's case, and a mix is one case for all its user types,
    /// so a hook for one of them would run for all of them, or for none.
    /// </summary>
    private static IEnumerable<string> TargetedHooks(Type type, (MethodInfo Method, int Share)[] users) =>
        from method in type.GetMethods(PublicMethods | BindingFlags.NonPublic)
        from hook in method.GetCustomAttributes<TargetedAttribute>()
        from target in hook.Targets ?? []
        where users.Any(user => user.Method.Name == target)
        select $"has a [{hook.GetType().Name[..^"Attribute".Length]}] method, {method.Name}, that targets the [User] method {target}; a mix sets up and cleans up for all its user types at once, so leave out Target.";

    private static IEnumerable<string> Problems(MethodInfo method, int share)
    {
        if (method.GetParameters().Length > 0) yield return $"has a [User] method, {method.Name}, that takes parameters; a visit takes none.";
        // The mix is one case, whose results the engine scales by its first method's count alone.
        if (method.GetCustomAttribute<UserAttribute>()!.OperationsPerInvoke is var operations and not 1)
            yield return string.Create(CultureInfo.InvariantCulture, $"has a [User] method, {method.Name}, with OperationsPerInvoke = {operations}; a visit counts as one operation.");
        if (!IsAwaitable(method.ReturnType))
            yield return $"has a [User] method, {method.Name}, that returns {method.ReturnType.Name}; a visit returns Task or ValueTask, so its steps can be awaited.";
        if (share is < 1 or > UserType.MaxShare)
            yield return string.Create(CultureInfo.InvariantCulture, $"has a [User] method, {method.Name}, with Share = {share}; a share is from 1 to {UserType.MaxShare:N0}.");
    }

    private static bool IsAwaitable(Type type) =>
        type == typeof(Task) || type == typeof(ValueTask)
        || (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Task<>) || type.GetGenericTypeDefinition() == typeof(ValueTask<>)));
}
