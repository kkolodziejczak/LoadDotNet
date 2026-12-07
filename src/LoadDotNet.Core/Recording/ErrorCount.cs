using System.Globalization;

namespace LoadDotNet.Core.Recording;

/// <summary>How many calls failed for one reason.</summary>
/// <param name="Reason">
/// Why they failed, on one line: the exception's type and message ("TimeoutException: too slow"), or the reason the
/// call gave.
/// </param>
/// <param name="Count">How many calls failed for it.</param>
public sealed record ErrorCount(string Reason, long Count)
{
    /// <summary>The count, then the reason: "2,500 × TimeoutException: too slow".</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Count:N0} × {Reason}");
}
