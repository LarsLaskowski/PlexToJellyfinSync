# Plan: Do not open an existing entry at the NFO temporary path

Source: Issue #325
Tier: security — the change decides which file a write reaches: a symbolic link at the temporary path can today redirect it outside the configured local roots.
Security areas touched: Path mapping and file writes

## Problem / root cause

`NfoWriter.WriteTempFileAsync` opens `<target>.tmp` with `FileMode.Create`, which opens and truncates an existing entry
instead of creating a file, following symbolic links. `SaveAsync` calls it for updates and creations alike.

## Verified facts

| # | Claim | Evidence | Status |
| - | ----- | -------- | ------ |
| 1 | `<target>.tmp` is opened with `FileMode.Create` | `NfoWriter.WriteTempFileAsync`, called only by `SaveAsync` | confirmed |
| 2 | A FIFO there blocks the write | the open is write-only without a non-blocking flag; same mechanism as #278 (record 0036); the AC1 test shows it on the unfixed head | confirmed |
| 3 | A symbolic link there makes the write truncate and fill the file it points to | probe with the same `open` flags: linked file overwritten | confirmed |
| 4 | Issue: "the rename replaces the link" | probe: `rename` moves the link itself, so the **target becomes the symbolic link** to the foreign file; `File.Move(overwrite: true)` calls `rename` (runtime `FileSystem.Unix.cs`, `MoveFile`); worse than the issue states | refuted |
| 5 | `File.Delete` removes the entry itself, never what a link points to, and returns silently when nothing is there | runtime `FileSystem.Unix.cs`, `DeleteFile`: `unlink`, `ENOENT` returns | confirmed |
| 6 | `File.Delete` on a directory throws `UnauthorizedAccessException`, the type thrown today | same method maps `EISDIR` to `EACCES`; probe: `unlink` of a directory gives `EISDIR` | confirmed |
| 7 | `FileMode.CreateNew` opens no existing entry, a dangling link included | runtime `SafeFileHandle.Unix.cs`: `O_CREAT \| O_EXCL`; probe: `EEXIST` on a dangling link | confirmed |
| 8 | A leftover regular file passes its mode to a created NFO | `FileMode.Create` keeps the existing inode, and `PreserveFileMode` returns when no target exists | confirmed |
| 9 | Record 0036 is unreleased | `git tag --contains` of its commit is empty; newest remote tag is `v1.6.1`, older than the record | confirmed |

The runtime source was read on its `main` branch.

## Acceptance criteria

- AC1: With a FIFO at `<target>.tmp`, an update and a creation both finish with their normal outcome; the target is a
  regular file with the new watch state, and nothing is left at `<target>.tmp`.
- AC2: With a symbolic link at `<target>.tmp`, the write finishes with its normal outcome; the file the link points to
  keeps its content (or, for a dangling link, is not created), the target is a regular file and no link, and nothing is
  left at `<target>.tmp`.
- AC3: With a leftover regular file at `<target>.tmp`, a created NFO holds only the new content and has the file mode of
  any newly created file, not the leftover's.
- AC4: With a directory at `<target>.tmp`, the write fails with `UnauthorizedAccessException`; the directory and the
  existing target stay unchanged.

## Tests per criterion

| AC | Test(s) | Test file |
| -- | ------- | --------- |
| AC1 | `NfoWriterTempPathFifoIsReplaced` (rows: update, creation) | `NfoWriterTests.cs` |
| AC2 | `NfoWriterTempPathSymbolicLinkIsReplaced` (rows: update, creation; the linked file lies outside the mapped root), `NfoWriterTempPathDanglingLinkIsReplaced` | `NfoWriterTests.cs` |
| AC3 | `NfoWriterTempPathLeftoverFileIsReplaced` | `NfoWriterTests.cs` |
| AC4 | `NfoWriterTempFileCleanupFailureSurfacesOriginalError` (exists, adapted) | `NfoWriterTests.cs` |

- AC1 runs on Linux only (`mkfifo`), AC2 to AC4 on every system but Windows.
- AC1 needs the hang guard of `NfoWriterExistingNfoFifoSkips`. Here the write blocks opening the FIFO for *writing*,
  so the releaser opens it for *reading*. The Tester moves the guard into one private helper that both tests use.
- AC2: the linked file needs a folder outside the mapped root, so the writer is created with a root below
  `_tempDirectory`, or the file is placed in a second folder the test cleans up.
- AC3: the leftover is longer than the new NFO and has mode 0600; the expected mode is read from a file the test
  creates next to it.
- AC4 pins existing behavior and passes before and after the change, so it cannot fail first.

## Approach

In `WriteTempFileAsync`, call `File.Delete(tempPath)` first and open the stream with `FileMode.CreateNew` instead of
`FileMode.Create`; the other stream arguments stay. A short comment says why: the entry must not be opened, and
`CreateNew` closes the gap between the two calls. The method's XML summary names the removal. `SaveAsync` and its
cleanup stay as they are; the call lies inside its `try`, so a failed delete surfaces as the item's error.

No new log line: removing a leftover is routine.

`CreateNew` guards only against an entry that appears between the delete and the open. No input reaches that window
without a seam in production code, which is not worth adding for one flag, so **no test fails if it is reverted to
`Create`**. The Reviewer and Security check the flag in the diff.

Early draft PR: no

## Options considered

Record 0038 holds them with the reasons: remove then create exclusively (chosen); skip a non-regular entry like a target
(Linux only, blocks the item for good); create exclusively without removing (a leftover blocks the item); a random name
per write (leftovers pile up in the media folders).

## Affected projects and types

| Project | Type / file | Change |
| ------- | ----------- | ------ |
| `PlexToJellyfinSync.Service` | `NfoWriter.WriteTempFileAsync` | delete, then `FileMode.CreateNew` |
| `PlexToJellyfinSync.Tests` | `NfoWriterTests` | tests above, shared hang guard |

## Signatures (for the Dev's skeleton)

None: no API member is added or changed, so step 4 has nothing to build.

## Test files

`tests/PlexToJellyfinSync.Tests/NfoWriterTests.cs`. No call site of a changed signature.

Adapted by the Tester: `NfoWriterTempFileCleanupFailureSurfacesOriginalError` gets the AC4 category, an assertion that
the directory still exists, and an assert message that no longer says "Opening a temp path" (the removal fails now);
`NfoWriterExistingNfoFifoSkips` uses the shared hang guard, its assertions unchanged.

Files no unit test can cover: none.

## Areas

`docs/areas/path-mapping-and-nfo.md` (+90 words): *Atomic replace*, *Concurrent writers*, *Limits and errors*.

## Documentation updates

Dev, once the code is green:

- `docs/areas/path-mapping-and-nfo.md`
  - *Atomic replace*, first bullet: replace "(an existing file of that name is overwritten)". An existing entry of that
    name (a leftover file, a FIFO, a symbolic link) is removed, never opened, and what a link points to is not touched;
    the file is then created only if nothing is there. A directory of that name is not removed and fails the item.
  - *Concurrent writers*, the bullet on other processes: a second instance can also remove the temporary file of the
    first, so an unfinished file can become the target.
  - *Limits and errors*, the bullet on a failure to read, create or write: removing an existing entry joins the steps
    that can fail; a temporary file that stayed is "removed", not "overwritten", by the next write.
  - *Related decisions*: add 0038.
- `docs/ARCHITECTURE.md`, item 6 (`NfoWriter`): the sibling temporary file is newly created after any existing entry at
  its path is removed, with a link to 0038.

Checked and left as they are: *Root containment* (its link statement still holds for links in the folders above a
target), `docs/ARCHITECTURE.md` item 7 and *State file* in `docs/areas/sync-pipeline.md` (`StateStore` is unchanged),
record 0003 (released, still true), `README.md`, `SECURITY.md`, `.squad/project.md`, `docs/UNIT_TESTS.md`.

## Architecture check

"A path is written only inside a configured local root" is strengthened. "Existing files change only in their watch
fields" and the per-item error isolation are untouched.

## Security considerations

- [x] No limits on parsed input change.
- [x] Exceptions: `UnauthorizedAccessException` or `IOException` from the removal, and `IOException` ("already exists")
  when an entry appears in the gap. Both are caught per item and logged like today's failures of the same open.
- The removal acts on the entry `<target>.tmp` only, after the containment check of the target in the same folder.
- `SaveAsync`'s cleanup also deletes an entry that appeared in the gap. That is the same path the next write would clear,
  and it removes the entry, never a link's destination.
- Remaining: links in the folders above the target are followed as before (record 0004), and an attacker with write
  access to the folder can still swap the file between its creation and the rename.

## Decision records

- `docs/decisions/0038-entry-at-the-nfo-temporary-path-is-removed.md` (Proposed)
- `docs/decisions/0036-non-regular-nfo-target-is-skipped.md` (unreleased, edited in place: its last consequence now
  points to 0038)

## Out of scope / follow-ups

`StateStore.WriteTempFileAsync` opens `state.json.tmp` with `FileMode.Create` in the same way. It lies in the
application's own `/config` volume and in another area, so it becomes a linked issue.
