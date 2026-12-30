# Plan: Do not open an existing entry at the state file's temporary path

Source: Issue #355
Tier: security — the change adds a guard that confines where a write lands (a link at the temporary path can no longer redirect it).
Security areas touched: State on disk

## Problem / root cause

`StateStore.WriteTempFileAsync` (`src/PlexToJellyfinSync.Service/State/StateStore.cs`) opens `state.json.tmp` with
`FileMode.Create`, which uses whatever stands there. A FIFO blocks the open while `SetHighWaterMarkAsync` holds
`_gate`, so the history run never ends. A symbolic link makes the write fill the file it points to, and `File.Move`
then installs the link as `state.json`. A leftover regular file passes its mode on to a newly created `state.json`.

## Verified facts

| # | Claim | Evidence | Status |
| - | ----- | -------- | ------ |
| 1 | The temporary file is opened with `FileMode.Create` | `StateStore.WriteTempFileAsync`, read | confirmed |
| 2 | `NfoWriter` removes the entry and creates exclusively since #325 | `NfoWriter.WriteTempFileAsync`: `File.Delete`, then `FileMode.CreateNew`; record 0038 | confirmed |
| 3 | `File.Delete` removes a FIFO, a link (also dangling) and a leftover file without following it, and does nothing when no entry exists | The tests of #325 (`NfoWriterTempPath…`) exercise exactly these cases against the same calls; pull request #356 reports all 692 tests passing | confirmed |
| 4 | `File.Delete` on a directory throws `UnauthorizedAccessException` on Unix, the type the open throws today | `NfoWriterTempFileCleanupFailureSurfacesOriginalError` expects it from the same call | confirmed |
| 5 | The directory exists before `WriteTempFileAsync` runs, so `File.Delete` cannot fail on a missing folder | `SetHighWaterMarkAsync` creates it first | confirmed |
| 6 | A failed mark write fails the history run and leaves the mark, so the entries are read again | `SyncOrchestrator.ProcessHistoryAsync`; `docs/areas/sync-pipeline.md`, *Limits and errors* | confirmed |
| 7 | Record 0038 is unreleased | `git ls-remote --tags origin`: newest tag v1.6.1; `git tag --contains e041496` is empty | confirmed |
| 8 | `StateStore.cs`, `StateStoreTests.cs` and `NfoWriterTests.cs` carry no diagnostic today | *Analyzer gate* in a scratch worktree with all three files touched: 0 diagnostics | confirmed |

## Acceptance criteria

- AC1: With a FIFO at `state.json.tmp`, `SetHighWaterMarkAsync` finishes without opening it, whether or not
  `state.json` exists; `state.json` is then a regular file with the new mark and nothing is left at `state.json.tmp`.
- AC2: With a symbolic link at `state.json.tmp`, the write succeeds, the file the link points to keeps its content (a
  dangling link's destination is not created), `state.json` is no link and holds the new mark, and nothing is left at
  `state.json.tmp`.
- AC3: With a leftover regular file at `state.json.tmp` and no `state.json`, the created `state.json` holds nothing of
  the leftover's content and has the mode of a newly created file, not the leftover's.
- AC4: With a directory at `state.json.tmp`, the write fails with `UnauthorizedAccessException`; the directory still
  exists and `state.json` keeps its mark.

## Tests per criterion

| AC | Test(s) | Test file |
| -- | ------- | --------- |
| AC1 | `StateStoreTempPathFifoIsReplaced` (rows: `state.json` exists, is missing) | `StateStoreTests.cs` |
| AC2 | `StateStoreTempPathSymbolicLinkIsReplaced` (same two rows), `StateStoreTempPathDanglingLinkIsReplaced` | `StateStoreTests.cs` |
| AC3 | `StateStoreTempPathLeftoverFileIsReplaced` | `StateStoreTests.cs` |
| AC4 | `StateStoreSetHighWaterMarkAsyncWriteFailurePreservesExistingFile` (exists; extended) | `StateStoreTests.cs` |

AC1 runs on Linux only, the others on every system but Windows, as in `NfoWriterTests`. AC1 to AC3 fail on the unfixed
code; AC4 pins behavior that already holds and passes before and after.

Removing `File.Delete` fails AC1 to AC3 (`CreateNew` then throws). Changing `CreateNew` back to `Create` fails no test:
it matters only for an entry that appears between the two calls, which no test can place there without a seam in
production code. The Reviewer checks it by reading.

## Approach

In `StateStore.WriteTempFileAsync`, call `File.Delete(tempPath)` before the open and open with `FileMode.CreateNew`,
with the comment and the summary wording of `NfoWriter.WriteTempFileAsync`. Nothing else in production changes: the call
already sits inside the `try` whose `catch` cleans up and rethrows.

Tests: the FIFO helpers of `NfoWriterTests` are needed by a second class, so they move to one shared static class
`UnixSpecialFile` instead of being copied. `CreateFifo` and `ReadFileType` move unchanged. The waiting part of
`WriteWithHangGuardAsync` becomes `WaitWithHangGuardAsync`, which takes the already started call; the method in
`NfoWriterTests` stays as a thin wrapper that starts the write, waits through the helper and returns the outcome. The
existing NFO tests keep their assertions. `StateStoreTests` create `_tempDirectory` before placing an entry and check the
result with the existing `AssertVersionOneFileAsync` plus `FileInfo.LinkTarget`.

Early draft PR: no

## Options considered

1. **Remove the entry, then create exclusively, inline in `StateStore`** (chosen) — what the issue asks for and what
   `NfoWriter` does.
2. **One production helper for both writers** — the shared part of this change is two statements; folding in the older
   twins (`TryDeleteTempFile`, `PreserveFileMode`) would rework `NfoWriter` without a change in behavior. Not here.
3. **Skip or fail on a non-regular entry, create without removing, or use a random name** — rejected in record 0038;
   for the state file the first two would keep the mark from ever being saved until someone cleans up by hand.

## Affected projects and types

| Project | Type / file | Change |
| ------- | ----------- | ------ |
| `PlexToJellyfinSync.Service` | `State/StateStore.cs` | `WriteTempFileAsync` removes the entry and creates exclusively |
| `PlexToJellyfinSync.Tests` | `StateStoreTests.cs` | new tests, AC4 test extended |
| `PlexToJellyfinSync.Tests` | `UnixSpecialFile.cs` (new) | shared FIFO helpers |
| `PlexToJellyfinSync.Tests` | `NfoWriterTests.cs` | uses the shared helpers |

## Signatures (for the Dev's skeleton)

No production member is added or changed, so the skeleton step has nothing to build. The Tester's shared test class
UnixSpecialFile is internal and static, with three static methods: CreateFifo (path), ReadFileType (path, returns the
type name) and WaitWithHangGuardAsync (the started call as a Task, FIFO path, releasing FileAccess, message for a blocked
call, cancellation token; returns a Task).

## Test files

- `tests/PlexToJellyfinSync.Tests/StateStoreTests.cs` — Tester. In the AC4 test, add the check that the directory still
  exists and reword the message "Opening a temp path that is a directory …", since the removal now fails, not the open.
- `tests/PlexToJellyfinSync.Tests/UnixSpecialFile.cs` — Tester, new.
- `tests/PlexToJellyfinSync.Tests/NfoWriterTests.cs` — Tester: call sites of the moved helpers, unused `using` lines.

Files no unit test can cover: none.

## Areas

- `docs/areas/sync-pipeline.md (+100 words)`: *State file* and *Related decisions*.

## Documentation updates

- `docs/areas/sync-pipeline.md` (Dev):
  - *State file*, the bullet on the atomic replace: an existing entry at `state.json.tmp` (a leftover file, a FIFO, a
    symbolic link) is removed, never opened, and what a link points to is not touched; the file is then created only if
    nothing is there; a directory of that name is not removed and fails the write. The list of failed writes gains the
    removal of that entry.
  - *State file*, the bullet on serialized access: there is no coordination with a second instance on the same
    directory, which can remove the first one's temporary file, so an unfinished file can become `state.json`.
  - *Related decisions*: record 0038.
- `docs/ARCHITECTURE.md` (Dev): the `StateStore` item says the temporary sibling is newly created after any existing
  entry at its path is removed, and links record 0038, as the `NfoWriter` item does.
- `docs/UNIT_TESTS.md` (Tester): the *Hang guard* bullet names `UnixSpecialFile` as the shared helper.

Swept without a hit: `README.md`, `SECURITY.md`, `docs/CONTRIBUTING.md`, `docs/areas/configuration.md`,
`docs/areas/path-mapping-and-nfo.md`, `.squad/project.md`. The repository has no changelog file.

## Architecture check

The state guarantee (incremental run plus full reconcile, records 0005 and 0027) is unchanged: file format, atomic
replace, kept file mode and the handling of a failed write stay as they are.

## Security considerations

- [x] Limits on parsed input: no limits, nothing is parsed.
- [x] Exceptions that reach a user-visible message: no new path. A failed mark write already fails the history run, and
  its message is recorded as the last error; for a directory at the temporary path it stays the runtime's
  access-denied message, as today.
- The removal acts on the entry itself, never on a link's destination; `CreateNew` refuses an entry that appears between
  removal and creation, so that write fails and the next history run tries again.
- Links in the folders above `State:Directory` are still followed; the operator sets that path.

## Decision records

- `docs/decisions/0038-entry-at-the-nfo-temporary-path-is-removed.md` — unreleased, the same decision: extended in place
  to cover the state file (title and index row now say "a temporary path"; the file name stays). No new record.

## Out of scope / follow-ups

- `state.json` itself being a FIFO or device: `ReadAsync` checks only `File.Exists` and then reads the file, so the read
  can block the same way. A separate defect on the read path (the NFO counterpart is record 0036): follow-up issue.

## Challenge notes

The plan for issue #355 holds up. I have one minor objection and no major ones.

**What I checked**

I built a scratch copy of the head, outside the repository, and ran a throwaway probe test there with the entry at `state.json.tmp`. Each case ran with and without an existing `state.json`.

- **Unfixed code:** all three symptoms reproduce.
  - A FIFO blocks the write.
  - A link, including a dangling one, ends up installed as `state.json`.
  - A leftover file with mode 0600 passes that mode on to the created file.
- **With the planned change** (`File.Delete`, then `FileMode.CreateNew`):
  - The FIFO, link, dangling link and leftover file cases pass, and nothing is left at the temporary path.
  - The existing `StateStore*` and `NfoWriterTemp*` tests pass too (66 of 66, probe included).
- **AC4:** a directory at the temporary path throws exactly `UnauthorizedAccessException` before and after the change, and the directory survives. AC4 therefore only pins behavior that already holds, as the plan says.
- **Scope:** `StateStore.cs:88` is the only `FileMode.Create` left under `src/`, so no sibling write path is missed.
- **Follow-up:** `ReadAsync` checks only `File.Exists` before `File.ReadAllBytesAsync`, as the plan's out-of-scope item says. It is a separate read-path defect, so a follow-up issue is right. I confirmed this by reading, not by running it.

I did not re-check facts 7 (record 0038 unreleased) and 8 (analyzer baseline), or the test result quoted from pull request #356.

**Objections**

1. **minor: `.squad/project.md`, *Security areas*, "State on disk" becomes incomplete.**
   - **Evidence:** the plan sets tier `security` because the change "adds a guard that confines where a write lands". The area line names only "the high-water-mark file against corruption and misreading". The plan lists `.squad/project.md` under "Swept without a hit". `.squad/routing.md` (*Scope of a product PR*) says a product PR updates that file when the change makes it untrue, and that the Reviewer treats a stale entry there like stale documentation.
   - **Instruction for the Dev:** in that line, replace "the high-water-mark file against corruption and misreading" with "the high-water-mark file against corruption, misreading and a write redirected through its temporary path". Leave the rest of the line as it is.
   - **Why minor:** it is a one-line documentation edit that changes no code, test or acceptance criterion.
