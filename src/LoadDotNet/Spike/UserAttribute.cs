using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;

namespace LoadDotNet.Spike;

// SPIKE: one user type of a mix. Derives from [Benchmark] so BenchmarkDotNet finds the class without a [Benchmark]
// method; [LoadMix] then keeps one case per class.
[AttributeUsage(AttributeTargets.Method)]
public sealed class UserAttribute([CallerLineNumber] int line = 0, [CallerFilePath] string file = "") : BenchmarkAttribute(line, file)
{
    public int Share { get; set; } = 1;

    public UserAttribute(string mix, [CallerLineNumber] int line = 0, [CallerFilePath] string file = "") : this(line, file) => Description = mix;
}
