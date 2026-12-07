using System.Runtime.CompilerServices;

namespace LoadDotNet.Core.Workers;

/// <summary>
/// When two kept values are one value to dispose: an object is the same object, and a struct is an equal copy, since
/// every copy of a struct that owns a resource disposes the same resource.
/// </summary>
internal sealed class KeptValueEquality : IEqualityComparer<object?>
{
    public static readonly KeptValueEquality Instance = new();

    private KeptValueEquality()
    {
    }

    // Stryker disable once Conditional : objects hash by identity here, so two different objects never get as far as Equals.
    public new bool Equals(object? x, object? y) => IsStruct(x) ? x!.Equals(y) : ReferenceEquals(x, y);

    // Stryker disable once Conditional : an object's own hash agrees with reference equality too; RuntimeHelpers only spares calling the user's override.
    public int GetHashCode(object? value) => IsStruct(value) ? value!.GetHashCode() : RuntimeHelpers.GetHashCode(value);

    private static bool IsStruct(object? value) => value?.GetType().IsValueType == true;
}
