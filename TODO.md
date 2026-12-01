# TODO

Work agreed but not scheduled yet. Items planned for a slice say which one.

## Later

- **BenchmarkDotNet issue: engine-supplied timeline.** Ask the BenchmarkDotNet maintainers for an official
  measurement stage that custom engines can use for a per-second timeline: exported and plotted, but left out of
  `ResultStatistics`; allowed to have zero operations (today `BenchmarkRunnerClean` throws on `Operations == 0`);
  drawn by the R and ScottPlot exporters. Not needed for correct results: LoadDotNet writes its own timeline file.

## Planned

- **Slice 2:** reject two `[LoadTest]` profiles with the same `Name` but different settings. BenchmarkDotNet merges
  them into one job today, and nothing after the merge can tell.
- **Slice 2:** validate durations up front (a window that rounds to zero gives no result).
- **Slice 4:** per-second timeline as LoadDotNet's own CSV file; BenchmarkDotNet's own output stays unchanged.
- **Slice 4:** give BenchmarkDotNet equal-size batches of calls instead of one measurement, so Error and StdDev
  show; Mean and Ratio stay exact.
- **Slice 5:** document the timer floor (on Windows a tick is 100 ns, so calls shorter than that show p50 as "-").
- **Check:** whether histogram rows allocated during the window show up in MemoryDiagnoser's Allocated column.
