# 0037: An existing `movie.nfo` found while choosing the target goes straight to the update

- **Status:** Proposed
- **Date:** 2026-12-27
- **Area:** Path mapping and NFO
- **Source:** Issue #17
- **Supersedes:** —

## Context

With the default movie filename strategy `NfoWriter` looks for `movie.nfo` to choose the target, then takes the lock of
that target and asks again whether it exists. On a network share each question can be a round trip, for every movie
with a `movie.nfo` in every full reconcile. The target lock is keyed by the chosen path, so the choice has to come
before the lock. The application never deletes an NFO file and replaces one by a rename; other programs can delete one
at any time.

## Options considered

1. **Reuse only the answer "exists"; decide "missing" under the lock** — saves the repeated check; a file another
   program removes during the wait fails its item.
2. **Reuse both answers, as the issue proposes** — for a video named `movie.<ext>` (and for `<video>.nfo`, were it
   checked before the lock) two waiting writers would both see "missing" and both create the file, the second
   discarding the first one's file.
3. **Option 1, but treat a file gone at the read as missing** — keeps the outcome of the rare removal, at the price of
   error handling for two different failures (the file type check on Linux, the open elsewhere) and a second way into
   the creation.
4. **Keep both checks** — no risk, but the cost stays.

## Decision

Option 1: when choosing the target finds `movie.nfo`, the write goes straight to the update; in every other case the
existence of the target is checked under its lock. The rules are stated in
[Path mapping and NFO](../areas/path-mapping-and-nfo.md#targets).

## Consequences

- One metadata call less per write of a movie with a `movie.nfo`; the gain has not been measured. The file type check
  ([0036](0036-non-regular-nfo-target-is-skipped.md)) stays.
- A `movie.nfo` another program removes while the write waits is no longer created again or silently skipped: the item
  fails and is written at its next write. Before, this could happen only between the second check and the read.
- An answer "exists" may be reused only while the application itself never deletes an NFO file; a change that does has
  to revisit this decision.
