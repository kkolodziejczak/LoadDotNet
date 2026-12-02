# TODO

Work agreed but not scheduled yet. Items planned for a slice say which one.

## Later

- **BenchmarkDotNet issue: engine-supplied timeline.** Ask the BenchmarkDotNet maintainers for an official
  measurement stage that custom engines can use for a per-second timeline: exported and plotted, but left out of
  `ResultStatistics`; allowed to have zero operations (today `BenchmarkRunnerClean` throws on `Operations == 0`);
  drawn by the R and ScottPlot exporters. Not needed for correct results: LoadDotNet writes its own timeline file.

## Planned

- **Slice 4:** per-second timeline as LoadDotNet's own CSV file; BenchmarkDotNet's own output stays unchanged.
- **Slice 4:** give BenchmarkDotNet equal-size batches of calls instead of one measurement, so Error and StdDev
  show; Mean and Ratio stay exact.
- **Slice 4:** stages need a load shape that `LoadProfile` does not have yet: today it holds one optional
  `ArrivalRate` and one leading `RampUp`, and `ArrivalModel.For` picks the model from them. Before stages, give the
  profile a shape (a list of stages, each a rate or a worker count over time) so a new model is one new class
  (raised by the Codex and Neon reviews).
- **Slice 4:** the summary shows an OutlierMode column for load jobs (`DontRemove`). Decide with the batches above,
  which are the first thing outlier removal could touch.
- **Decide:** open model with a large `MaxQueue` and a slow service. Arrivals still queued when the window ends are
  worked off during the drain; if that takes longer than `DrainTimeoutSeconds`, the busy workers count as abandoned
  and the message says they were stuck in a call. Options: count the leftover arrivals as dropped, or say so.
- **Check:** the open model's idle-waiter queue can hold stale entries: a worker that wakes itself leaves its entry
  behind, and a rare interleaving adds two entries per arrival (Codex forced 10,000 entries for 10,000 arrivals). It
  never loses a wake-up; the cost is memory inside the window. A fix must keep the no-lost-wake-up guarantee.
- **Check:** whether histogram rows allocated during the window show up in MemoryDiagnoser's Allocated column.
