using BenchmarkDotNet.Running;

// dotnet run -c Release -- --filter *OrdersApi*   (start samples/SampleApi first)
// dotnet run -c Release -- --filter *Lookup*
BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
