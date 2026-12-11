using System.Globalization;
using System.Reflection;
using LoadDotNet.Core.Running;

namespace LoadDotNet.Configuration;

/// <summary>
/// The class's member that a profile's <see cref="LoadTestSettings.Shape"/> names, read as BenchmarkDotNet reads a
/// [ParamsSource]: a public property, field or method without parameters, static or not.
/// </summary>
internal static class ShapeSource
{
    // FlattenHierarchy: the engine reads BenchmarkDotNet's generated subclass, which inherits the class's static members too.
    private const BindingFlags PublicMembers = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;

    /// <summary>Each worker keeps three counters per second of the window: 24 bytes, of at most 1 GiB in all.</summary>
    private const double MaxTimelineBytes = 1L << 30;

    private const double MaxSeconds = 86_400;

    /// <summary>The shape the settings name, read from <paramref name="instance"/>; null when they name none. Call once the problems are checked.</summary>
    public static LoadShape? Of(object instance, LoadTestSettings settings) =>
        settings.Shape is { } name ? (LoadShape)Read(Member(instance.GetType(), name)!, instance)! : null;

    /// <summary>Why the shape the settings name cannot run, in the class's terms; empty when it can, or when they name none.</summary>
    /// <param name="type">The case's class.</param>
    /// <param name="instance">
    /// Gives the instance an instance member is read from, with the case's [Params] set, as the run reads it. It is asked
    /// for only when the settings name a shape, and before a static member is read too, as that may read static [Params].
    /// </param>
    /// <param name="settings">The profile.</param>
    public static IEnumerable<string> Problems(Type type, Func<object> instance, LoadTestSettings settings) =>
        settings.Shape is not { } name || string.IsNullOrWhiteSpace(name) ? []
        : ReadProblem(type, instance, name, out var shape) is { } problem ? [problem]
        : [.. StageProblems(name, shape!), .. WorkerProblems(name, shape!, settings), .. SizeProblems(name, shape!, settings)];

    /// <summary>Why the member cannot give a shape; null when it gave one.</summary>
    private static string? ReadProblem(Type type, Func<object> instance, string name, out LoadShape? shape)
    {
        shape = null;
        if (Member(type, name) is not { } member) return $"has Shape = \"{name}\", but no public property, field or method {name} without parameters.";
        if (TypeOf(member) != typeof(LoadShape)) return $"has Shape = \"{name}\", but {name} gives {TypeOf(member).Name}, not LoadShape.";
        try
        {
            var owner = instance();
            shape = (LoadShape?)Read(member, IsStatic(member) ? null : owner);
        }
        catch (Exception exception)
        {
            var thrown = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
            return $"has Shape = \"{name}\", but reading {name} threw {thrown.GetType().Name}: {thrown.Message}";
        }
        return shape is null ? $"has Shape = \"{name}\", but {name} is null." : null;
    }

    private static IEnumerable<string> StageProblems(string name, LoadShape shape) =>
        shape.Stages.Count == 0 ? [$"has Shape = \"{name}\" with no stage; add RampTo or Hold."] : [];

    /// <summary>A worker shape sets the workers itself, so the settings for the open model's workers do not apply.</summary>
    private static IEnumerable<string> WorkerProblems(string name, LoadShape shape, LoadTestSettings settings)
    {
        if (shape.IsOpen) yield break;
        if (settings.Workers != 0) yield return $"has Shape = \"{name}\", a worker shape, and Workers = {settings.Workers}: the shape sets the workers, so remove Workers.";
        if (settings.MaxQueue != 0) yield return $"has Shape = \"{name}\", a worker shape, and MaxQueue, which applies only to a rate shape.";
        if (shape.Peak == 0) yield return $"has Shape = \"{name}\", a worker shape that never has a worker.";
    }

    /// <summary>
    /// A phase lasts at most a day, and its per-second timelines take at most 1 GiB: the measured phase's or the warmup's,
    /// whichever is longer, as both run with the shape's workers.
    /// </summary>
    private static IEnumerable<string> SizeProblems(string name, LoadShape shape, LoadTestSettings settings)
    {
        if (shape.Duration.TotalSeconds > MaxSeconds) return [$"has Shape = \"{name}\", which lasts longer than 86,400 seconds (one day)."];
        var seconds = Math.Max(shape.Duration.TotalSeconds, settings.WarmupSeconds);
        var workers = settings.WorkersFor(shape);
        return workers * Math.Ceiling(seconds) * 24 > MaxTimelineBytes
            ? [string.Create(CultureInfo.InvariantCulture,
                $"has Shape = \"{name}\" with {workers:N0} workers over {seconds:N0} seconds: each worker keeps 24 bytes per second of a phase, and at most 1 GiB is allowed.")]
            : [];
    }

    private static MemberInfo? Member(Type type, string name) =>
        type.GetMember(name, MemberTypes.Property | MemberTypes.Field | MemberTypes.Method, PublicMembers)
            .FirstOrDefault(member => member is not MethodInfo method || method.GetParameters().Length == 0);

    private static Type TypeOf(MemberInfo member) => member switch
    {
        PropertyInfo property => property.PropertyType,
        FieldInfo field => field.FieldType,
        _ => ((MethodInfo)member).ReturnType,
    };

    private static bool IsStatic(MemberInfo member) => member switch
    {
        PropertyInfo property => property.GetMethod?.IsStatic == true,
        FieldInfo field => field.IsStatic,
        _ => ((MethodInfo)member).IsStatic,
    };

    private static object? Read(MemberInfo member, object? instance) => member switch
    {
        PropertyInfo property => property.GetValue(instance),
        FieldInfo field => field.GetValue(instance),
        _ => ((MethodInfo)member).Invoke(instance, null),
    };
}
