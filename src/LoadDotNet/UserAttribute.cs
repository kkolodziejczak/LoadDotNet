using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using LoadDotNet.Mixes;

namespace LoadDotNet;

/// <summary>
/// One user type of a <see cref="LoadMixAttribute"/> class: the method is one visit, and <see cref="Share"/> says how
/// often this type comes against the others. The method must be public, take no parameters and return
/// <see cref="Task"/> or <see cref="ValueTask"/> (or their generic forms).
/// </summary>
/// <remarks>
/// It is a [Benchmark] attribute underneath, so BenchmarkDotNet finds the class; the mix runs as one case, shown as
/// the row "Mix". [User] methods run only in a mix: never alone, nor under another job of the class. A class with
/// [User] methods but no [LoadMix] gets one row, under the job <c>NotInAMix</c>, which fails with the reason.
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UserAttribute : BenchmarkAttribute, IConfigSource
{
    /// <summary>
    /// A mix profile of its own, which the mix filter keeps only in a class without [LoadMix]: there it gives the class
    /// the case that fails with the reason, since such a class may have no LoadDotNet attribute that could. It never
    /// runs a visit.
    /// </summary>
    private static readonly IConfig Rules = new LoadMixAttribute { Name = MixFilter.NotInAMix, Workers = 1 }.Config;

    /// <summary>The engine factory of that profile, by which the mix filter tells it from a user's profile of the same name.</summary>
    internal static IEngineFactory NotInAMixEngine { get; } = Rules.GetJobs().Single().Infrastructure.EngineFactory;

    /// <summary>Marks a method as a user type of its class's mix.</summary>
    /// <param name="sourceCodeLineNumber">Filled in by the compiler, for BenchmarkDotNet's links to the source.</param>
    /// <param name="sourceCodeFile">Filled in by the compiler, for BenchmarkDotNet's links to the source.</param>
    public UserAttribute([CallerLineNumber] int sourceCodeLineNumber = 0, [CallerFilePath] string sourceCodeFile = "")
        : base(sourceCodeLineNumber, sourceCodeFile) => Description = "Mix";

    /// <summary>
    /// This type's share of the visits, against the shares of the class's other user types: from 1, the default, to
    /// 1,000,000. Shares 3 and 1 give about three visits of the first type for each of the second.
    /// </summary>
    public int Share { get; set; } = 1;

    /// <summary>What makes a [User] method in a class without [LoadMix] fail with the reason instead of running alone.</summary>
    public IConfig Config => Rules;
}
