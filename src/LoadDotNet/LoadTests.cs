using BenchmarkDotNet.Reports;

namespace LoadDotNet;

/// <summary>Turns a BenchmarkDotNet run into a result a CI job can act on.</summary>
public static class LoadTests
{
    /// <summary>
    /// 0 when every benchmark ran and passed; 1 when one failed (a load limit broken, an error, a build failure) or a
    /// critical validation error stopped the run. BenchmarkDotNet's own runner does not report failed cases through
    /// the process exit code, so return this from Main:
    /// <code>return LoadTests.ExitCode(BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args));</code>
    /// </summary>
    /// <param name="summaries">What BenchmarkRunner or BenchmarkSwitcher returned.</param>
    public static int ExitCode(IEnumerable<Summary> summaries)
    {
        ArgumentNullException.ThrowIfNull(summaries);
        return summaries.Any(Failed) ? 1 : 0;
    }

    /// <inheritdoc cref="ExitCode(IEnumerable{Summary})"/>
    /// <param name="summary">What BenchmarkRunner returned.</param>
    public static int ExitCode(Summary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return ExitCode([summary]);
    }

    private static bool Failed(Summary summary) =>
        summary.HasCriticalValidationErrors || summary.Reports.Any(report => !report.Success);
}
