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
