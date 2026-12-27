# Spec: Check an existing `movie.nfo` only once per write

Source: Issue #17
Status: Draft

## Problem

With the default `Nfo:MovieFilenameStrategy` (`PreferExistingMovieNfo`), every write of a movie whose folder holds a
`movie.nfo` asks the file system twice whether that same file exists: once to choose the target, once to decide between
update and creation. On a network share each question can be a round trip, repeated for every such movie in every full
reconcile, even when nothing changes. The gain has not been measured.

No other case repeats a check: without a `movie.nfo` the two checks concern two different files, and the other
strategies, episodes, seasons and series check their target once.

## Scenarios

- S1: Given the default strategy and an existing `movie.nfo`, when the movie is written, then `movie.nfo` is updated or
  left unchanged as today, after one existence check instead of two.
- S2: Given the default strategy and no `movie.nfo`, when the movie is written, then `<video>.nfo` is updated, created
  or skipped as today.

## Errors and edge cases

- E1: Several writers reach the same missing `<video>.nfo` at once: the first creates it, the later ones update it. An
  "is missing" answer obtained before a writer's turn is never reused.
- E2: Another program removes `movie.nfo` between the check and the read: the item fails with the usual per-item error,
  nothing is created, and its next write chooses the target anew. Today this happens only in the short moment after the
  second check; now also while the writer waits for its turn.
- E3: Another program creates `movie.nfo` after the check: this write uses `<video>.nfo`, as today.
- E4: The target lies outside every mapped local root: refused with the same warning, nothing read or written, whether
  or not a `movie.nfo` exists there.
- E5: The local path contains `..` segments: the existence answer is about the normalized path that is then written,
  never about another file.

## Non-functional requirements

- N1: No new setting, log line or dependency; targets, file content, outcomes and counters stay as they are, E2 aside.

## Acceptance criteria

- AC1: With the default strategy, a write of a movie with an existing `movie.nfo` makes one existence check on it
  before reading it, and updates or skips it as before (S1, N1).
- AC2: With the default strategy and no `movie.nfo`, `<video>.nfo` is the target, and whether it exists is decided
  during the writer's turn: of concurrent writes to a missing file exactly one reports "created" (S2, E1, E3).
- AC3: When `movie.nfo` was found but is gone when it is read, the write fails with an error and creates neither
  `movie.nfo` nor `<video>.nfo` (E2).
- AC4: A target outside every mapped root is refused with today's warning also when a `movie.nfo` exists there, and the
  path checked for existence is the normalized path that is written (E4, E5).

## Out of scope

- The file type check before the open (decision 0036) and the check that preserves the file mode when a changed file is
  saved: they answer other questions.
- Any other reduction of file system calls, such as caching across items or runs.

## Open questions

- May the answer be reused although it was obtained before the writer's turn? Answered: only "exists". The application
  never deletes an NFO file and replaces it by a rename, so only another program can make that answer stale (E2), and
  coordination with other programs is already excluded (*Concurrent writers* in the area document).

## Area documents

- `docs/areas/path-mapping-and-nfo.md`: *Targets* says when `movie.nfo` is looked for; *Limits and errors* gets the
  outcome of E2.

## Challenge notes

Mode `spec`, `specs/feature-17-nfo-exists-once/spec.md`, head 70ae315.

The core of the spec holds up against the code:
- The double check is real: `src/PlexToJellyfinSync.Service/NfoWriter.cs:444`, then `:623`.
- Reusing only "exists" is the right correction to the issue's literal fix. Reusing "missing" from before the lock (`:619`) would break the serialization of concurrent creates.
- The basis for the answered open question is confirmed. `NfoWriter` deletes only `<target>.tmp` and replaces the target by a rename (`SaveAsync`).
- No accepted decision record is contradicted. 0036's type check stays.

No major objections. There are four minor ones.

1. **minor: *Problem*, "No other case repeats a check: without a `movie.nfo` the two checks concern two different files" is wrong for a video named `movie.<ext>`.**
   - Evidence: for `/m/movie.mkv`, `Path.ChangeExtension` (`NfoWriter.cs:428`) and `Path.Combine(directory, "movie.nfo")` (`:427`) give the same path; I ran this and they are equal. With the file missing, the same path is checked at `:444` and again at `:623`.
   - Instruction (Lead): replace the sentence with "Without a `movie.nfo` the two checks concern two different files, except for a video itself named `movie.<ext>`, where both concern `movie.nfo`; that second check stays, because a 'missing' answer is decided during the writer's turn (E1)." In E1, name this case as one where `<video>.nfo` is `movie.nfo`.
   - Why minor: E1 and AC2 already require the right behavior. Only the factual claim is wrong, but it could lead a Dev to drop the second check for this case.

2. **minor, changes AC4: the second half ("the path checked for existence is the normalized path that is written", E5) cannot fail on any build.**
   - Evidence: `File.Exists` normalizes its argument itself. I ran `File.Exists("<dir>/nonexistent/../movie.nfo")` on SDK 11.0.101 with only `<dir>/movie.nfo` present and it returned `True`. The unnormalized check at `:444` and the normalized one at `:623` therefore already give the same answer.
   - Instruction (Lead): word it as an outcome: "a local path with `..` segments that stays under a mapped root updates the `movie.nfo` in the normalized folder". Mark it as a regression criterion that passes today. The Dev needs no extra normalization step for E5.

3. **minor, changes AC1 and AC2: as written, both can pass on a wrong build.**
   - **AC1:** the count of checks has no seam, because `File.Exists` is static. A test that only updates or skips an existing `movie.nfo` passes on today's code.
     - The observable proof is AC3 while a writer waits. Today the second check sees "missing" and creates the file; afterwards the write fails.
     - Instruction (Lead): say in AC1 that the single check is proven through AC3. Add to AC3 "removed while the write waits for its turn, with `Sync:CreateMissingNfo` = `true`".
     - Instruction (Tester): this can be made deterministic without a new production seam. `WatchStateUpdated` is logged inside the lock (`UpdateExistingAsync`, called at `:625`). A logger double can start the second write to the same `movie.nfo` from that callback and then delete the file. The second write runs synchronously through its existence check up to `WaitAsync` (`:612`-`:619`).
   - **AC2:** the existing `NfoWriterConcurrentWritesToSameTargetNeverRace` (`tests/PlexToJellyfinSync.Tests/NfoWriterTests.cs`) does not assert the outcomes and does not guarantee that the writes overlap.
     - Instruction (Tester): assert that exactly one outcome is "created", and make sure the later writers have started before the first has created the file. Cover both a normally named video and one named `movie.<ext>`.
   - No file under `tests/` mentions `movie.nfo` today, so S1 also needs plain regression tests: one for an update and one for unchanged content.

4. **minor: E2 understates what changes for the user.**
   - Evidence:
     - Today, a `movie.nfo` removed while the writer waits is recreated immediately when `Sync:CreateMissingNfo` is `true`, and silently skipped when it is `false` (`:623`-`:631`). Afterwards both cases become an item error.
     - In the history run the high-water mark still advances past a failed item (`docs/areas/sync-pipeline.md:54`). "Its next write" is then normally the next full reconcile, not the next poll.
   - Instruction (Lead): state both today-outcomes and this delay in E2, and in the *Limits and errors* text planned for `docs/areas/path-mapping-and-nfo.md`. On Linux the error is `Could not read the file type of '<target>': …` from the type check when the file is gone before that check. Elsewhere it is the open's file-not-found error. AC3 should therefore not fix one exception type for all systems.
   - Why minor: it needs another program to delete the file within a short window, and the spec already accepts the error.

Not verified: the size of the gain on a real network share. The spec already says it has not been measured. On Linux the `statx` type check (`UpdateExistingAsync`) still follows, so an unchanged movie goes from three metadata calls before the open to two, not to one. The pull request text should not claim more than that.
