using BenchmarkDotNet.Running;
using LoadDotNet;

// dotnet run -c Release -- --filter *OrdersApi*        (start samples/SampleApi first)
// dotnet run -c Release -- --filter *SignedInUsers*   (start samples/SampleApi first)
// dotnet run -c Release -- --filter *ShopVisitors*    (start samples/SampleApi first)
// dotnet run -c Release -- --filter *Lookup*
// The exit code is 1 when a case failed, for example a load limit was broken: a CI step fails with it.
return LoadTests.ExitCode(BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args));
