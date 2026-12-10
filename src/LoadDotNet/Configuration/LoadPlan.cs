using LoadDotNet.Core.Running;

namespace LoadDotNet.Configuration;

/// <summary>What a load case runs: its workers, its measured phase and, unless it has none, its warmup.</summary>
internal sealed record LoadPlan(int Workers, LoadProfile Measured, LoadProfile? Warmup);
