# Plan: Season and series aggregation without an intermediate list

Source: Issue #15 | [spec.md](spec.md)
Tier: standard — the loop that derives a watch state is rewritten in production code; no security control changes.
Security areas touched: Path mapping and file writes (`SeriesAggregateWriter` is listed there; no path or write changes)

## Problem / root cause

See *Problem* in [spec.md](spec.md).

## Verified facts

| # | Claim | Evidence | Status |
| - | ----- | -------- | ------ |
| 1 | The issue's location `SyncOrchestrator.cs:204`/`227` is current | The calls are in `SeriesAggregateWriter.cs:86` and `:107` | refuted |
| 2 | Each call copies the watch states | Both pass `[.. x.Select(…)]` to an `IReadOnlyCollection<WatchInfo>` parameter (`WatchAggregator.cs:17`) | confirmed |
| 3 | These are the only production callers | Search for `WatchAggregator` in `src/` | confirmed |
| 4 | `Aggregate` reads its input up to three times | `Count`, `All`, `Select(…).Max()` in `WatchAggregator.cs` | confirmed |
| 5 | Existing tests compile against an `IEnumerable<WatchInfo>` parameter | `WatchAggregatorTests` passes `List<WatchInfo>` and `[]` | confirmed |
| 6 | No existing test asserts an aggregate's play count | Search for `PlayCount` in the assertions under `tests/` | confirmed |
| 7 | The files to change carry no diagnostic today | Release build of `b3a3a11` with SARIF logs in a scratch worktree: none in them | confirmed |

## Tests per criterion

| AC | Test(s) | Test file |
| -- | ------- | --------- |
| AC1 | `WatchAggregatorAllWatchedSequenceReturnsPlayCountOneAndNewestLastPlayed`, `WatchAggregatorPartiallyWatchedSequenceReturnsUnwatchedState`, `WatchAggregatorEmptySequenceReturnsUnwatchedState` | `tests/PlexToJellyfinSync.Tests/WatchAggregatorTests.cs` |
| AC2 | `WatchAggregatorAllWatchedSequenceIsReadOnce`, `WatchAggregatorPartiallyWatchedSequenceStopsAtFirstUnwatched`, `WatchAggregatorUnwatchedSequenceStopsAtFirstChild`, `WatchAggregatorEmptySequenceIsReadOnce` | `tests/PlexToJellyfinSync.Tests/WatchAggregatorTests.cs` |
| AC3 | `SeriesAggregateWriterAllWatchedWritesPlayCountOne`, `SeriesAggregateWriterPartiallyWatchedWritesPlayCountZero` | `tests/PlexToJellyfinSync.Tests/SeriesAggregateWriterTests.cs` |
| AC4 | manual: the Reviewer confirms in the diff that neither type holds a `ToList`, `ToArray`, collection expression or other buffer over the watch states, nor a type check for collections | — |

Inputs:

- The sequence tests use a private iterator method of the test class (`yield return`, so no collection) that records
  how often a read starts and which children were handed out. No new test double.
- AC1, all watched: children with play counts such as 2 and 3, one `null` last-played time, the newest time not last. A
  sum or maximum of play counts, or "last one wins", fails.
- AC2, partly watched: watched, unwatched, watched. Exactly the first two are handed out, in one read; an up-front copy
  hands out three.
- AC3: episodes whose play count is set above 1.

Written in mode `tests-first` (they fail on the skeleton, which reads more than once):
`WatchAggregatorAllWatchedSequenceIsReadOnce`, `WatchAggregatorPartiallyWatchedSequenceStopsAtFirstUnwatched` and
`WatchAggregatorUnwatchedSequenceStopsAtFirstChild`. `WatchAggregatorEmptySequenceIsReadOnce` and the tests of AC1 and
AC3 hold on the skeleton, because the result does not change: deferred to mode `coverage`.

## Approach

`Aggregate` takes `IEnumerable<WatchInfo>` and reads it in one `foreach`:

- an unwatched child returns `new WatchInfo()` at once (unwatched, `0`, no time);
- otherwise it notes that there was a child and keeps the newer last-played time. The running value starts as `null`,
  never as `DateTimeOffset.MinValue`; a `null` child time never replaces a present one;
- after the loop, watched and play count `1` when there was a child, else the unwatched state.

One code path for every input. `SeriesAggregateWriter` passes `season.Select(x => x.Episode.Watch)` and
`mapped.Select(x => x.Episode.Watch)` directly; nothing else in it changes. The XML documentation of `children` says that
the sequence is read once and only up to the first unwatched child.

**Skeleton body:** today's body with `children.Any() == false` instead of the `Count` check. A throwing body or a zero
value would break tests that pass today (*Skeleton* in `.squad/stack.md`). `SeriesAggregateWriter` stays as it is until
mode `implement`: its collection expressions compile against the new parameter.

Early draft PR: no

## Options considered

1. **`IEnumerable<WatchInfo>` with a single loop** — chosen.
2. **Pass an upstream collection (issue)** — none exists: `mapped` holds episodes with their local paths.
3. **Change the parameter type only, keep the LINQ calls** — repeats the projection up to three times (N2).
4. **Copy inside `Aggregate`** — moves the allocation instead of removing it (AC4).

## Affected projects and types

| Project | Type / file | Change |
| ------- | ----------- | ------ |
| `PlexToJellyfinSync.Service` | `WatchAggregator.cs` | Parameter type, single-pass body, XML documentation |
| `PlexToJellyfinSync.Service` | `SeriesAggregateWriter.cs` | Two call sites in `WriteMappedAggregatesAsync` |

## Signatures (for the Dev's skeleton)

- `public static WatchInfo Aggregate(IEnumerable<WatchInfo> children)` — replaces the parameter type of the
  existing method. The body the skeleton takes is in *Approach*.

## Test files

`tests/PlexToJellyfinSync.Tests/WatchAggregatorTests.cs` and
`tests/PlexToJellyfinSync.Tests/SeriesAggregateWriterTests.cs`, both existing and extended.

Existing call sites to adapt: none. The existing tests of both classes stay unchanged, above all the three last-played
cases of `WatchAggregatorTests` (minimum value, mixed, none).

Files no unit test can cover: none.

## Areas

none: the aggregation rule in `docs/areas/sync-pipeline.md` (*Season and series aggregates*) stays true word for word.

## Documentation updates

none. `docs/ARCHITECTURE.md` (`WatchAggregator`, `SeriesAggregateWriter`) and `docs/UNIT_TESTS.md` name neither the
parameter type nor the copy, and the repository has no changelog file.

## Architecture check

No guarantee is touched. `WatchAggregator` stays the static, stateless, single implementation of the aggregation rule,
and the split of decision 0018 is unchanged.

## Security considerations

- [x] Limits on parsed input: no limits.
- [x] Exceptions that can reach a user-visible message: none.

The mapped paths, target directories and the write through `IMediaItemWriter` are not edited.

## Decision records

none: no decision beyond the obvious fix.

## Out of scope / follow-ups

As *Out of scope* in the spec; no follow-up issue.
