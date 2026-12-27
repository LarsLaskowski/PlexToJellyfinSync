# Plan: Check an existing `movie.nfo` only once per write

Source: Issue #17 | [spec.md](spec.md)
Tier: standard — the outcome of a `movie.nfo` removed during a write changes (E2), so it is a behavior change; no security control is created, changed or removed.
Security areas touched: Path mapping and file writes; `.nfo` / XML handling

## Problem / root cause

See [spec.md](spec.md), *Problem*.

## Verified facts

| # | Claim | Evidence | Status |
| - | ----- | -------- | ------ |
| 1 | With the default strategy an existing `movie.nfo` is checked in `ResolveMoviePath` and again in `WriteAsync` | read in `src/PlexToJellyfinSync.Service/NfoWriter.cs` | confirmed |
| 2 | The issue's line numbers 194 and 338 | the methods stand elsewhere in the current file | refuted |
| 3 | Reusing the answer as the issue proposes is safe for both values | `ResolveMoviePath` runs before `GetTargetLock`; for `movie.mkv` both paths are `movie.nfo`: only "exists" is safe | refuted |
| 4 | The application deletes only `<target>.tmp` and replaces a target by a rename | `SaveAsync`, `TryDeleteTempFile` | confirmed |
| 5 | `File.Exists` normalizes `..` lexically, like `Path.GetFullPath` | Devil's Advocate ran it on SDK 11.0.101 (spec challenge, objection 2) | confirmed |
| 6 | `WatchStateUpdated` is logged after the rename and while the target lock is held | `UpdateExistingAsync`, called inside the `try` of `WriteAsync` | confirmed |
| 7 | A second `WriteAsync` runs synchronously up to `WaitAsync` on the held lock | no `await` stands before it in `WriteAsync` | confirmed |
| 8 | A file gone before the update fails with an `IOException` or a type derived from it | `NativeMethods.IsRegularFile` throws `IOException`; elsewhere `FileStream` throws `FileNotFoundException` | confirmed |
| 9 | The three code files to edit carry no analyzer diagnostic today | *Analyzer gate* in a scratch worktree with a one-character edit in each: 0 diagnostics | confirmed |

## Tests per criterion

All in `NfoWriterTests`, on real files, each with its criterion id.

| AC | Test(s) | Test file |
| -- | ------- | --------- |
| AC1 | `NfoWriterExistingMovieNfoUpdatesIt`, `NfoWriterUnchangedMovieNfoSkips`, `NfoWriterMovieNfoRemovedWhileWaitingThrows` | `tests/PlexToJellyfinSync.Tests/NfoWriterTests.cs` |
| AC2 | `NfoWriterWaitingWritersToMissingNfoCreateItOnce` | `tests/PlexToJellyfinSync.Tests/NfoWriterTests.cs` |
| AC3 | `NfoWriterMovieNfoRemovedWhileWaitingThrows` | `tests/PlexToJellyfinSync.Tests/NfoWriterTests.cs` |
| AC4 | `NfoWriterMovieNfoOutsideMappedRootIsSkipped`, `NfoWriterMovieNfoBehindParentSegmentsUpdatesIt` | `tests/PlexToJellyfinSync.Tests/NfoWriterTests.cs` |

Only `NfoWriterMovieNfoRemovedWhileWaitingThrows` fails on today's code; the others are regression tests that pass
before and after the change.

- **Updates / unchanged:** the video is `Heat (1995).mkv` beside a `movie.nfo`. Updated: `movie.nfo` carries the watch
  state. Unchanged: outcome skipped, content identical. In both no `Heat (1995).nfo` appears.
- **Removed while waiting** (data rows: `CreateMissingNfo` `true`, `false`): a first write changes `movie.nfo`. From
  the logger callback of its `Updated watch state` entry the test starts a second write of the same video, then deletes
  `movie.nfo`. The first write reports updated. The second throws an `IOException` or a derived type
  (`Assert.ThrowsAsync<IOException>`), and `movie.nfo`, `Heat (1995).nfo` and both `.tmp` files are absent.
- **Create once** (data rows: `Heat (1995).mkv`, `movie.mkv`): a first write updates the existing `<video>.nfo`; its
  callback deletes that file, then starts two writes with different play counts. Of those two exactly one reports
  created and one updated, in either order. This is the input only the check under the lock handles: reusing "missing"
  makes both report created.
- **Outside the root:** the mapped root is a subfolder, the video and a `movie.nfo` lie beside it. Outcome skipped, the
  exact warning of `TargetOutsideMappedRoots` naming that `movie.nfo`, content unchanged.
- **Parent segments:** the local path is `<root>/missing/../Heat (1995).mkv`; the `movie.nfo` in `<root>` is updated.

## Approach

`NfoWriter` only, private members:

- `ResolveMoviePath` and `ResolveTargetPath` return a named tuple `(string Path, bool KnownToExist)`. It is `true` only
  in the default strategy's branch that found `movie.nfo`; every other branch, including "not found", returns `false`,
  meaning "not checked or missing". The XML documentation says so.
- `WriteAsync` deconstructs the tuple, normalizes the path with `Path.GetFullPath` as before and keeps the root check,
  the lock and their order. The condition under the lock becomes `knownToExist || File.Exists(targetPath)`, with a
  comment on why only "exists" is reused. The method grows by the deconstruction and the comment only.
- No handling for a file that is gone: the exception reaches the per-item isolation like every other read failure.

Test seam: `RecordingNfoWriterLogger` gets a settable callback property `OnEntry` (`Action<string>?`), called with the
message after the entry is recorded. The test clears it on its first call, so later writes do not trigger it again.
Waits on the started writes use the test's cancellation token.

Early draft PR: no

## Options considered

The reasons are in [0037](../../docs/decisions/0037-movie-nfo-existence-answer-is-reused.md).

1. **Reuse only "exists"** — chosen.
2. **Reuse both answers (the issue's suggestion)** — lost: concurrent writers would both create a missing file.
3. **Reuse "exists" and fall back to creation when the file is gone** — lost: extra control flow for a rare removal by
   another program, whose failure is already isolated per item.
4. **Leave the code as it is** — lost: the repeated check is real and avoidable with a small change.

## Affected projects and types

| Project | Type / file | Change |
| ------- | ----------- | ------ |
| `PlexToJellyfinSync.Service` | `NfoWriter.cs` | reuse the answer "exists" |
| `PlexToJellyfinSync.Tests` | `NfoWriterTests.cs`, `RecordingNfoWriterLogger.cs` | tests, callback |

## Signatures (for the Dev's skeleton)

none: only private members change, and `INfoWriter` stays as it is.

## Test files

`tests/PlexToJellyfinSync.Tests/NfoWriterTests.cs`, with the double in
`tests/PlexToJellyfinSync.Tests/RecordingNfoWriterLogger.cs`.

Existing test code that calls a changed signature: none.

Files of the change no unit test can cover: none.

## Areas

- `docs/areas/path-mapping-and-nfo.md (+130 words)`: *Targets*, *Concurrent writers*, *Limits and errors*, *Related
  decisions*.

## Documentation updates

By the Dev, once the code is green:

- `docs/areas/path-mapping-and-nfo.md`
  - *Targets*, default strategy row: `movie.nfo` is used when it exists at the start of the write, before the writer's
    turn.
  - *Concurrent writers*: that look for `movie.nfo` happens before the turn; whether any other target exists is decided
    during it.
  - *Limits and errors*: a `movie.nfo` another program removes between the look and the read fails the item, whatever
    `Sync:CreateMissingNfo` is, and nothing is created. On Linux the message is the existing `Could not read the file
    type of '<target>': …`, or the open's error when the file goes after that check; elsewhere it is the open's error.
    The item is written at its next write, after a history run normally the next full reconcile (link *Incremental
    history run* in the sync pipeline area).
  - *Related decisions*: 0037.
- `docs/ARCHITECTURE.md`, item `NfoWriter`, bullet on the lock of `WriteAsync`: the look for `movie.nfo` that chooses
  the target precedes the lock, and only its answer "exists" is reused, with a link to 0037.

Swept without a hit to change: `README.md`, `docs/CONTRIBUTING.md`, `docs/areas/configuration.md`,
`docs/areas/sync-pipeline.md`, `.squad/project.md`, `docs/UNIT_TESTS.md` (its row of the logger double names no
behavior).

## Architecture check

- *Existing files change only in their watch fields*: the update path is unchanged.
- *A path is written only inside a mapped root*: the root check keeps its place before the lock and any open.
- *Failures are isolated per item*: the new failure uses that path.
- Writers of one target stay serialized: the read, the comparison and the replace remain under the lock.

## Security considerations

- [x] Limits: no limits added; the size bound and the file type check still run on every update, reused answer or not.
- [x] Exceptions that can reach the user: the two existing I/O errors of *Documentation updates*, through the existing
  per-item error; no new text.

## Decision records

- `docs/decisions/0037-movie-nfo-existence-answer-is-reused.md` (Proposed)

## Out of scope / follow-ups

As in the spec; no follow-up issue.

## Challenge notes

The plan holds up: no major objection, one minor one. I checked it by reading and tracing the code. I built nothing and ran no tests.

**Checked and confirmed** (`/home/user/PlexToJellyfinSync/src/PlexToJellyfinSync.Service/NfoWriter.cs`)
- **Root cause:** line 444 checks `movie.nfo`, and line 623 checks the same path again under the lock. No other target is checked twice before the update/create choice. `PreserveFileMode` (line 322) asks a different question and is rightly out of scope.
- **Reusing only "exists" is needed:** the path is resolved before `GetTargetLock`. For `movie.<ext>`, `movieNfo` and `videoNfo` are the same path, so reusing "missing" would let two waiting writers both create it.
- **The application never makes "exists" stale:** it deletes only `<target>.tmp` and replaces the target by rename.
- **The main test works:** `WatchStateUpdated` is logged after the rename and inside the lock, and nothing is awaited in `WriteAsync` before `WaitAsync`. The second write therefore picks `movie.nfo` and queues before the callback deletes it. On today's code the two data rows end as Created and Skipped, so both fail first, as the plan says.
- **Exception type:** `IsRegularFile` throws `IOException`, and `FileStream` throws types derived from it. `Assert.ThrowsAsync<IOException>` accepts both.
- **History mark:** `docs/areas/sync-pipeline.md` line 54 confirms that the mark advances past a failed item.
- **Scope, tier and documents:** `INfoWriter` stays unchanged. `standard` fits, because the root check keeps its place and no guard changes. I found no further document that says when `movie.nfo` is looked for.

**Objections**

1. **minor** - *Tests per criterion*, "Create once": the plan says "reusing 'missing' makes both report created". By my trace that holds only for the `movie.mkv` row.
   - **Evidence:** in the `Heat (1995).mkv` row there is no `movie.nfo`, so a build that reuses "missing" sends the first write to creation too, although `Heat (1995).nfo` exists. It logs `Created NFO ...`, not `Updated watch state in ...`, so the callback never fires and the two waiting writes never start.
   - **Instruction for the Tester:** in `NfoWriterWaitingWritersToMissingNfoCreateItOnce`, first assert that the first write reports updated and that the callback started both writes. Only then await them and assert their outcomes. A wrong build then fails on a clear assertion instead of a null task.
   - **Why minor:** the test design and the criterion stay as they are; only the assertion order and the stated reason for that row are affected.
