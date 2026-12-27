# Spec: Check an existing `movie.nfo` only once per write

Source: Issue #17
Status: Approved by Lead

## Problem

With the default `Nfo:MovieFilenameStrategy` (`PreferExistingMovieNfo`), every write of a movie whose folder holds a
`movie.nfo` asks the file system twice whether that same file exists: once to choose the target, once to decide between
update and creation. On a network share each question can be a round trip, repeated for every such movie in every full
reconcile, even when nothing changes. The gain has not been measured.

Without a `movie.nfo` the two checks concern two different files, except for a video itself named `movie.<ext>`, where
both concern `movie.nfo`; that second check stays, because a "missing" answer is decided during the writer's turn (E1).
The other strategies, episodes, seasons and series check their target once.

## Scenarios

- S1: Given the default strategy and an existing `movie.nfo`, when the movie is written, then `movie.nfo` is updated or
  left unchanged as today, after one existence check instead of two.
- S2: Given the default strategy and no `movie.nfo`, when the movie is written, then `<video>.nfo` is updated, created
  or skipped as today.

## Errors and edge cases

- E1: Several writers reach the same missing `<video>.nfo` at once (for a video named `movie.<ext>` that file is
  `movie.nfo`): the first creates it, the later ones update it. An "is missing" answer obtained before a writer's turn
  is never reused.
- E2: Another program removes `movie.nfo` between the check and the read: the item fails with the usual per-item error
  and nothing is created, whatever `Sync:CreateMissingNfo` is. Today a file removed while the writer waits for its turn
  is created again at once (`true`) or skipped silently (`false`). The item's next write chooses the target anew; after
  a history run that is normally the next full reconcile, because the mark advances past a failed item.
- E3: Another program creates `movie.nfo` after the check: this write uses `<video>.nfo`, as today.
- E4: The target lies outside every mapped local root: refused with the same warning, no file opened or written,
  whether or not a `movie.nfo` exists there.
- E5: The local path contains `..` segments but stays under a mapped root: the `movie.nfo` of the normalized folder is
  found and updated, as today.

## Non-functional requirements

- N1: No new setting, log line or dependency; targets, file content, outcomes and counters stay as they are, E2 aside.

## Acceptance criteria

- AC1: With the default strategy, a write of a movie with an existing `movie.nfo` updates it, or skips it when nothing
  changed, as before, and does not ask again whether it exists; that there is no second check is proven through AC3
  (S1, N1).
- AC2: With the default strategy and no `movie.nfo`, `<video>.nfo` is the target, and whether it exists is decided
  during the writer's turn: of several writes waiting for the same missing file exactly one reports "created" and the
  others update it, also for a video named `movie.<ext>` (S2, E1, E3).
- AC3: When `movie.nfo` was found but is removed while the write waits for its turn, the write fails with an I/O error
  and creates neither `movie.nfo` nor `<video>.nfo`, with `Sync:CreateMissingNfo` `true` and `false` (E2).
- AC4: A target outside every mapped root is refused with today's warning also when a `movie.nfo` exists there, and a
  local path with `..` segments that stays under a mapped root updates the `movie.nfo` of the normalized folder; both
  hold today and must stay (E4, E5).

## Out of scope

- The file type check before the open (decision 0036) and the check that preserves the file mode when a changed file is
  saved: they answer other questions.
- Any other reduction of file system calls, such as caching across items or runs.

## Open questions

- May the answer be reused although it was obtained before the writer's turn? Answered: only "exists". The application
  never deletes an NFO file and replaces it by a rename, so only another program can make that answer stale (E2), and
  coordination with other programs is already excluded (*Concurrent writers* in the area document).

## Area documents

- `docs/areas/path-mapping-and-nfo.md`: *Targets* and *Concurrent writers* say when `movie.nfo` is looked for;
  *Limits and errors* gets the outcome of E2, with both error texts and the delay after a history run.

## Challenge

No major objections; the four minor ones:

1. *A video named `movie.<ext>` checks the same missing path twice* — accepted: *Problem* and E1 name the case, AC2
   covers it.
2. *The normalized-path half of AC4 cannot fail, since `File.Exists` normalizes its argument* — accepted: E5 and AC4 are
   worded as an outcome that holds today; no normalization step is planned.
3. *AC1 and AC2 could pass on a wrong build* — accepted: AC1 is proven through AC3, AC3 names the removal during the
   wait, AC2 fixes the outcomes of waiting writers. The plan takes the logger callback as the seam and adds the plain
   tests for an updated and an unchanged `movie.nfo`.
4. *E2 understates the change* — accepted: E2 states both of today's outcomes and the delay until the next reconcile,
   and AC3 fixes no exception type beyond an I/O error.

The gain stays unmeasured. On Linux the file type check follows, so an unchanged movie goes from three metadata calls
before the open to two; the pull request claims no more than that.
