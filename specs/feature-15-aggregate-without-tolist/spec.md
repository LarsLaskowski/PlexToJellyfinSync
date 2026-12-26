# Spec: Season and series aggregation without an intermediate list

Source: Issue #15
Status: Draft

## Problem

For every season and every series aggregate, the sync copies the episodes' watch states into a new collection only to
hand them to the aggregation, which reads them and drops the copy. The operator of a large library pays for these
short-lived allocations in every reconcile and for every show a history run touches. The cost is small per show (one
reference per episode, twice) and nothing the operator sees is wrong today.

The code has moved since the issue was filed: the two calls are in `SeriesAggregateWriter.WriteMappedAggregatesAsync`,
and the copy is written as a collection expression (`[.. season.Select(…)]`, `[.. mapped.Select(…)]`) instead of
`.ToList()`. It is still a copy, forced by the `IReadOnlyCollection<WatchInfo>` parameter of
`WatchAggregator.Aggregate`.

## Scenarios

- S1: Given a show with mapped episodes, when a reconcile or a history run writes its aggregates, then `season.nfo` and
  `tvshow.nfo` receive the same watch state as before, by the rule in
  [Season and series aggregates](../../docs/areas/sync-pipeline.md#season-and-series-aggregates).

## Errors and edge cases

- E1: No watch states at all: the aggregate is unwatched, with play count `0` and no last-played time, as today.

## Non-functional requirements

- N1: No collection of the episodes' watch states is built for a season or series aggregate.
- N2: The aggregation reads its input once. Today it reads it up to three times (count, watched check, newest
  last-played time), which would repeat the projection once the input is no longer a collection.

## Acceptance criteria

- AC1: `WatchAggregator.Aggregate` accepts a sequence that is not a collection and returns for it the watch state the
  aggregation rule gives: all watched, partly watched, and empty (S1, E1).
- AC2: `WatchAggregator.Aggregate` enumerates its input at most once, whether all, some or none of the episodes are
  watched or the input is empty (N2).
- AC3: `SeriesAggregateWriter` passes the watch states of a season and of a series to the aggregation without copying
  them into a collection first, and the season and series items it writes are unchanged (S1, N1).

## Out of scope

- The list of mapped episodes and the grouping by season in `SeriesAggregateWriter`: both are read more than once.
- Any change to the aggregation rule, the `.nfo` content, the target directories or the requests to Plex.
- A measured performance target: the issue names none.

## Open questions

- Does the copy the issue describes still exist? Answered: yes, at the moved location (*Problem*).
- Can an upstream collection be passed instead, as the issue suggests? Answered: no, the upstream list holds episodes
  with their local paths, not watch states, so the aggregation has to accept a sequence.

## Area documents

- `docs/areas/sync-pipeline.md`: no change, the aggregation rule it states stays as it is.

## Challenge notes

Challenge of /home/user/PlexToJellyfinSync/specs/feature-15-aggregate-without-tolist/spec.md (mode spec, read-only; no build or tests run).

**What holds up**
- **The copies still exist.** They are at `src/PlexToJellyfinSync.Service/SeriesAggregateWriter.cs:86` and `:107`, forced by the `IReadOnlyCollection<WatchInfo>` parameter at `WatchAggregator.cs:17`. These are the only two production callers.
- **"Up to three times" (N2) is correct.** `WatchAggregator.cs` reads `Count`, then `All`, then `Select(...).Max()`.
- **Both open-question answers are correct.** The upstream list is `List<(MediaItem Episode, string Local)>`.
- **Scope and records fit.** Decision record 0018 and the aggregation rule in `docs/areas/sync-pipeline.md` are not contradicted, and the area document needs no change. The feature is not already present.

**Objections**

1. **minor, changes AC2: a build that only moves the copy passes every criterion.**
   - Evidence: an `Aggregate(IEnumerable<WatchInfo>)` that starts with `children.ToList()` (or `as IReadOnlyCollection<WatchInfo> ?? [.. children]`) accepts a non-collection (AC1) and enumerates its input once (AC2). `SeriesAggregateWriter` then copies nothing "into a collection first" (AC3). N1 is still violated and the allocation the issue reports remains. It is also the obvious shortcut to satisfy AC2.
   - Instruction: extend AC2 to "enumerates its input at most once **and does not buffer it into a collection**, ...". An enumeration-counting test cannot show this, so the plan should have the Reviewer check in the diff that `WatchAggregator.Aggregate` contains no `ToList`, `ToArray` or collection expression over its input.
   - Why minor: N1 already states the intent. Only the criterion's wording is missing.

2. **minor, changes AC1: nothing protects the aggregate's play count, and N2 forces that code to be rewritten.**
   - Evidence: `docs/areas/sync-pipeline.md:141-143` fixes the play count at `1` when all are watched and `0` otherwise. A search for `PlayCount` in assertions under `tests/` finds only `PlexClientTests.cs:798` and `:854`, neither about aggregates. `WatchAggregatorAllWatchedReturnsWatched` uses children with play counts 1 and 2 but asserts only `Watched` and `LastPlayed`. A single-pass rewrite that sums or takes the maximum of the play counts would pass every existing test. E1 also promises play count `0` for empty input, which `WatchAggregatorNoChildrenReturnsDefault` does not assert.
   - Instruction: have AC1 name all three fields (watched, play count, last-played time). The tests should assert play count `1` for an all-watched sequence whose children have other play counts, and `0` for partly watched and empty ones.
   - Why minor: AC1's "the watch state the aggregation rule gives" already implies it. The Tester only needs to know that existing tests do not cover it.

3. **minor: the last-played edge cases must survive the single pass.**
   - Evidence: today `Select(c => c.LastPlayed).Max()` ignores `null` values, returns `null` when all are `null`, and keeps a real `DateTimeOffset.MinValue`. A hand-written loop can break this, for example by using `MinValue` as its start value. `WatchAggregatorTests` covers these cases (`...WithMinValueLastPlayedReturnsMinValue`, `...WithMixedLastPlayedReturnsMaxOfPresentValues`, `...WithoutLastPlayedReturnsNull`). It passes `List<WatchInfo>`, so a separate fast path for collections would leave the sequence path untested.
   - Instruction: keep those three tests unchanged. The Dev uses one code path for all inputs, with no type check for collections.
   - Why minor: existing tests already catch the defect if there is only one path.
