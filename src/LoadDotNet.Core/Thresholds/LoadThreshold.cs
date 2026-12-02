using LoadDotNet.Core.Running;

namespace LoadDotNet.Core.Thresholds;

/// <summary>A limit a measured phase must stay within. A new kind of limit is one new subclass.</summary>
public abstract class LoadThreshold
{
    private protected LoadThreshold()
    {
    }

    /// <summary>Checks a measured phase against this limit.</summary>
    /// <param name="result">The measured phase.</param>
    /// <param name="operationsPerInvoke">Operations one call performs; at least 1.</param>
    /// <returns>Null when the phase stayed within the limit; otherwise a sentence that says by how much it did not.</returns>
    public abstract string? Check(LoadPhaseResult result, long operationsPerInvoke);
}
