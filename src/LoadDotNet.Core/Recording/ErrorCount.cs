using System.Globalization;

namespace LoadDotNet.Core.Recording;

/// <summary>How many calls failed for one reason.</summary>
/// <param name="Reason">
/// Why they failed, on one line: the exception's type and message ("TimeoutException: too slow"), or the reason the
/// call gave.
/// </param>
/// <param name="Count">How many calls failed for it.</param>
/// <param name="AtLeast">
/// The count is a lower bound: a worker saw more different reasons than it holds, so some calls that failed for this
/// reason may be counted under none. The order of reasons may then differ from the truth too.
/// </param>
public sealed record ErrorCount(string Reason, long Count, bool AtLeast = false)
{
    /// <summary>The count, then the reason: "2,500 × TimeoutException: too slow", or "≥ 2,500 × …" for a lower bound.</summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{(AtLeast ? "≥ " : "")}{Count:N0} × {Reason}");
}
