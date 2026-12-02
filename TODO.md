# TODO

Deferred work that is not part of the plan; the plan is in [PLAN.md](PLAN.md).

## Later

- **BenchmarkDotNet issue: engine-supplied timeline.** Ask the BenchmarkDotNet maintainers for an official
  measurement stage that custom engines can use for a per-second timeline: exported and plotted, but left out of
  `ResultStatistics`; allowed to have zero operations (today `BenchmarkRunnerClean` throws on `Operations == 0`);
  drawn by the R and ScottPlot exporters. Not needed for correct results: LoadDotNet writes its own timeline file.

## To check

- The open model's idle-waiter queue can hold stale entries: a worker that wakes itself leaves its entry
  behind, and a rare interleaving adds two entries per arrival (Codex forced 10,000 entries for 10,000 arrivals). It
  never loses a wake-up; the cost is memory inside the window. A fix must keep the no-lost-wake-up guarantee.
- Whether histogram rows allocated during the window show up in MemoryDiagnoser's Allocated column.
