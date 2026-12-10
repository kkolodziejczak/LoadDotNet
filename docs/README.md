# LoadDotNet documentation

- [Load models](load-models.md) covers closed vs open load, what `Workers` means in each, ramp-up, load over time with shapes, queueing, and due-time latency.
- [Settings reference](settings.md) documents every `[LoadTest]` property, its default and allowed range, default job names, and attribute placement.
- [Mixes](mixes.md) runs several kinds of users at once with `[LoadMix]` and `[User]`, times each request of a visit with `Load.Step`, and waits between them with `Load.Pause`.
- [Workers](workers.md) shows how each worker keeps its own login or client (`WorkerLocal<T>` and `[WorkerSetup]`), and how a call reports an error answer with `Load.Fail`.
- [Limits and CI](limits-and-ci.md) explains the strict defaults, how to relax them, pre-run checks, failure messages, and wiring `LoadTests.ExitCode` into CI.
- [Reading results](reading-results.md) explains each summary column, `Mean` and `Ratio` under load, `NA` and `-`, `EngineFactory`, and the log line.
- [Examples](examples.md) has copyable recipes for common load-testing setups.
