# Tasks: Season and series aggregation without an intermediate list

Plan: [plan.md](plan.md)

| # | Group | Task | Files | Criteria | Depends on | Owner | Done |
| - | ----- | ---- | ----- | -------- | ---------- | ----- | ---- |
| 1 | G1 | Skeleton: `Aggregate` takes `IEnumerable<WatchInfo>`, body as *Approach* says | `src/PlexToJellyfinSync.Service/WatchAggregator.cs` | AC1, AC2 | — | Dev | [ ] |
| 2 | G1 | Tests first: the three AC2 tests that fail on the skeleton | `tests/PlexToJellyfinSync.Tests/WatchAggregatorTests.cs` | AC2 | 1 | Tester | [ ] |
| 3 | G1 | Single-pass `Aggregate`; pass both projections without a copy | `src/PlexToJellyfinSync.Service/WatchAggregator.cs`, `src/PlexToJellyfinSync.Service/SeriesAggregateWriter.cs` | AC1, AC2, AC3, AC4 | 2 | Dev | [ ] |
| 4 | G1 | Coverage: the deferred tests | `tests/PlexToJellyfinSync.Tests/WatchAggregatorTests.cs`, `tests/PlexToJellyfinSync.Tests/SeriesAggregateWriterTests.cs` | AC1, AC2, AC3 | 3 | Tester | [ ] |
