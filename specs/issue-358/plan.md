# Plan: Do not block on a state file that is not a regular file

Source: Issue #358
Tier: standard — the state store handles an entry it cannot read safely in a new way; the check keeps a bad input from stalling the program and is no guard that decides what an attacker may reach.
Security areas touched: State on disk

## Problem / root cause

`StateStore.ReadAsync` (`src/PlexToJellyfinSync.Service/State/StateStore.cs`) guards the read with `File.Exists` only,
which is true for a FIFO, a device and a socket, and `DeserializeFileAsync` then calls `File.ReadAllBytesAsync`. On a
FIFO the open blocks for good while `_gate` is held. The history run (`SyncOrchestrator`) starts with
`GetHighWaterMarkAsync`, so it never ends; runs never overlap, so no later run starts either.

## Verified facts

| # | Claim | Evidence | Status |
| - | ----- | -------- | ------ |
| 1 | A FIFO at the path blocks the read, and cancelling does not help | probe on .NET 11: `File.ReadAllBytesAsync(fifo, token)` still unfinished 3 s after the start, token cancelled at 1 s | confirmed |
| 2 | A device that never ends is read without a useful bound | probe: `/dev/zero` ended in `OutOfMemoryException` with 4096 MiB allocated in total | confirmed |
| 3 | Both happen while the store's lock is held | `GetHighWaterMarkAsync` and `SetHighWaterMarkAsync` call `ReadAsync` between `_gate.WaitAsync` and `Release` | confirmed |
| 4 | `NfoWriter` skips such a target on Linux and bounds the read | `UpdateExistingAsync` (`NativeMethods.IsRegularFile`), `ReadExistingAsync`; records 0036, 0032 | confirmed |
| 5 | `/dev/null` reads as empty, so today a link to it is treated as corrupt and moved to `state.json.corrupt` | probe: 0 bytes read; `JsonException` branch of `ReadAsync` | confirmed |
| 6 | `File.Move(overwrite: true)` replaces a FIFO and a link to a device by the regular file, without touching the device | probe on both | confirmed |
| 7 | `PreserveFileMode` would copy the entry's mode: `0666` for a link to `/dev/zero` or `/dev/null` | probe: `File.GetUnixFileMode` | confirmed |
| 8 | With a dangling link at `state.json` the write of the mark already fails today, in `PreserveFileMode` | probe: `File.Exists` is true, `GetUnixFileMode` throws `FileNotFoundException` | confirmed |
| 9 | A regular file of more than 2 GB is refused, not read | probe with a 3 GiB sparse file: `IOException` | confirmed |
| 10 | `IsRegularFile` follows links and throws `IOException` when the type cannot be read | `src/PlexToJellyfinSync.Service/NativeMethods.cs` | confirmed |

## Acceptance criteria

All on Linux; `<path>` is the full path of `state.json`.

- AC1: With a FIFO, a socket or a symbolic link to a device at `<path>`, reading the mark returns "no mark" without
  opening the entry, logs exactly one entry — the warning `State file <path> is not a regular file; starting fresh with
  no high-water mark`, no exception attached — and leaves the entry in place, with no `.corrupt` or `.unsupported` copy.
- AC2: With such an entry at `<path>`, writing a mark succeeds, logs that warning once and leaves a regular
  `state.json` with the new mark, which the next read returns, and no `state.json.tmp`.
- AC3: The file written in AC2 has the mode of a newly created file, not the mode of the entry it replaced.
- AC4: A `state.json` that is a symbolic link to a regular file is read as before: its mark is returned, nothing is
  logged.
- AC5: When the file type cannot be read (a dangling symbolic link), reading returns "no mark" with the existing warning
  `Could not read state file <path>, starting fresh`, the attached `IOException` having the message `Could not read the
  file type of '<path>': <system error message>`; writing a mark fails with that exception, as it fails today with
  another, and the link stays.

## Tests per criterion

| AC | Test(s) | Test file |
| -- | ------- | --------- |
| AC1 | `StateStoreWithFifoReturnsNullAndLogsWarning`, `StateStoreWithSocketReturnsNullAndLogsWarning`, `StateStoreWithDeviceLinkReturnsNullAndLogsWarning` | `tests/PlexToJellyfinSync.Tests/StateStoreTests.cs` |
| AC2 | `StateStoreWithFifoIsReplacedByNextWrite`, `StateStoreWithDeviceLinkIsReplacedByNextWrite` | `tests/PlexToJellyfinSync.Tests/StateStoreTests.cs` |
| AC3 | `StateStoreWithFifoDoesNotPassItsFileModeOn` | `tests/PlexToJellyfinSync.Tests/StateStoreTests.cs` |
| AC4 | `StateStoreWithLinkToRegularFileReadsMark` | `tests/PlexToJellyfinSync.Tests/StateStoreTests.cs` |
| AC5 | `StateStoreWithDanglingLinkReturnsNullAndLogsReadFailure`, `StateStoreWithDanglingLinkFailsNextWrite` | `tests/PlexToJellyfinSync.Tests/StateStoreTests.cs` |

- All carry `[OSCondition(OperatingSystems.Linux)]`. The FIFO tests start the call with `Task.Run` and wait with
  `UnixSpecialFile.WaitWithHangGuardAsync`, `releaseAccess` `FileAccess.Write`.
- The device is `/dev/null`, never `/dev/zero`: on the unfixed code the latter takes gigabytes of memory (fact 2).
- AC3: set the FIFO's mode to `0777` first and compare the result with the mode of a file the test creates in the same
  directory, so the umask does not matter. Only the guard in `PreserveFileMode` makes this test pass.
- AC4 passes on the current code and is deferred to step 6; it fails when the check stops following links.

## Approach

- `ReadAsync`: inside the existing `try`, before `DeserializeFileAsync`, when
  `OperatingSystem.IsLinux() && NativeMethods.IsRegularFile(_filePath) == false`, log the new message and return a new
  `SyncStateFile`. Inside the `try`, so a type that cannot be read takes the existing `ReadFailed` branch (AC5).
- `PreserveFileMode`: on Linux, return without copying when the path is not a regular file. An `IOException` of the
  check is not caught: the write fails and the temporary file is removed, as today (fact 8).
- `StateStoreLog`: event id 6, `NonRegularFileIgnored`, `LogLevel.Warning`, text as in AC1.
- Nothing else changes: the write already replaces the entry (fact 6). A history run on such an entry logs the warning
  twice, once for its read and once for the read its write makes first, as other read errors do; then the entry is gone.
- The check repeats the condition of `NfoWriter.UpdateExistingAsync`; the shared part is `NativeMethods.IsRegularFile`.

Early draft PR: no

## Options considered

The options for the outcome and their reasons are in record 0039. In short:

- "No mark" with a warning, entry replaced by the next write: chosen.
- Move the entry aside: it has no content worth keeping.
- Fail the run until the operator acts: the mark is lost either way, and history stays unprocessed.
- A size bound as in 0032: alone it does not help with a FIFO; beside the check it only covers a huge regular file in
  the application's own directory (fact 9).

How the file type is checked was settled in record 0036 and is reused.

## Affected projects and types

| Project | Type / file | Change |
| ------- | ----------- | ------ |
| `PlexToJellyfinSync.Service` | `State/StateStore.cs` | file type check in `ReadAsync` and `PreserveFileMode`, their XML docs |
| `PlexToJellyfinSync.Service` | `State/StateStoreLog.cs` | new log message |
| `PlexToJellyfinSync.Tests` | `StateStoreTests.cs` | new tests |

## Signatures (for the Dev's skeleton)

- `public static partial void NonRegularFileIgnored(ILogger logger, string path);` in the internal `StateStoreLog`,
  complete with its `[LoggerMessage]` attribute in the skeleton. Nothing calls it before step 6, so every test above
  except AC4's fails on the skeleton.

## Test files

`tests/PlexToJellyfinSync.Tests/StateStoreTests.cs`, with the existing `RecordingStateStoreLogger` and
`UnixSpecialFile`. Existing call sites to adapt: none; no existing test puts a non-regular entry at `state.json`.
Files no unit test can cover: none.

## Areas

- Sync pipeline: `docs/areas/sync-pipeline.md (+150 words)` — *State file*, records and sources.

## Documentation updates

Dev, after the code is green:

- `docs/areas/sync-pipeline.md`, *State file*:
  - a new bullet before "Any other read error": what counts as not regular (after following links), not opened, the
    warning text, "no mark", not moved, replaced by the next write with the mode of a new file, Linux only, an entry
    exchanged between check and open not caught;
  - "Any other read error": a file type that cannot be read (a dangling link) belongs here and also fails the write of
    the mark, so the history run fails until the link is removed; a host that refuses the file-type call has the same
    effect;
  - the atomic-replace bullet: "keeping the existing file's Unix file mode" holds for a regular file;
  - the closing "In every 'no mark' case" list: add the entry that is not a regular file, and except the case in which
    the write fails.
- Same document, end: record 0039 in the list of records; `NativeMethods.cs` in the list of sources.
- `docs/ARCHITECTURE.md`, item 7 (`StateStore`): add "not regular" to "a missing, unreadable or unsupported file", with
  a link to record 0039.
- `.squad/project.md (+8 words)`, *Security areas*, "State on disk": add an entry that blocks the read to what the file
  is protected against. The Dev reports the text, the orchestrator writes it.

No setting changes, so `README.md` and `docs/areas/configuration.md` stay; no new test double, so `docs/UNIT_TESTS.md`
stays. The repository has no changelog file.

## Architecture check

The guarantee "incremental history run seeded on first start, plus a periodic full reconcile" (0005, 0027) is kept: the
new case joins the documented "no mark" cases. "Failures never stop the worker" (0006, 0013) is strengthened, since a
blocked open bypassed it.

## Security considerations

- [x] Byte or length limits on parsed input: no limits added (option rejected in 0039).
- [x] Exceptions that reach a user-visible message: the `IOException` of `IsRegularFile` can become the run's last error
  when the write of the mark fails (AC5). It carries the path of `state.json` and the system error text; today's
  `FileNotFoundException` carries the path as well.
- The entry's file mode is not taken over, so a link to a device does not make `state.json` writable by everyone (AC3).
- Check and open are two steps; an exchange between them needs write access to the state directory (accepted, as in 0036).

## Decision records

- `docs/decisions/0039-non-regular-state-file-means-no-mark.md` (Proposed)
- `docs/decisions/0036-non-regular-nfo-target-is-skipped.md` (unreleased): one sentence linking 0039

## Out of scope / follow-ups

None. The dangling link at `state.json` keeps failing the write, visibly and as today (fact 8): it can stand for a
volume that is not mounted, where replacing it would hide the mistake.

## Challenge notes

The plan holds up: root cause, approach, tier `standard`, alternatives and test design all survived the check. Two minor objections, both wording in the documents.

**What I checked**
- **Root cause:** `StateStore.ReadAsync` guards only with `File.Exists`, and both public methods call it while holding `_gate`. `StateStore` is the only code in `src` that opens `state.json`.
- **Probes on .NET 11.0.101:**
  - `File.Exists` is true for a socket, a dangling link and a link loop.
  - `GetUnixFileMode` on a dangling link throws `FileNotFoundException` (fact 8).
  - `File.Move(overwrite: true)` replaces a socket and a link to `/dev/null`, and leaves the device alone (fact 6; the socket was not covered there).
  - Not re-run: the FIFO, `/dev/zero` and 3 GiB probes.
- **Tests:** by reading, not running, every test except AC4's would fail on the skeleton.
  - The FIFO tests hit the hang guard.
  - A `/dev/null` link logs the corrupt error instead of the new warning.
  - A socket or dangling link gives the old `ReadFailed` entry or a different exception message.
- **`statx` refused:** a host that refuses the call then fails every history run that finds a state file. Record 0039 states and accepts this, so it is no objection.

**Objections**

1. **minor: record 0039, *Context*, has a wrong sentence about the restart.** It says a restart ends the stall. The FIFO stays at `state.json`, and `Worker.ExecuteAsync` calls `SafeProcessHistoryAsync` again after the start (`src/PlexToJellyfinSync/Worker.cs:126`), so the first history run after a restart blocks again. The wording fits an NFO target (0036), not this file. It is minor because the decision does not depend on it. Exact edit in `docs/decisions/0039-non-regular-state-file-means-no-mark.md`:
   - As it stands: "A FIFO there blocks the open, which no cancellation interrupts, so the history run never ends, and no later run starts, until the application is restarted; a device that never ends fills the memory."
   - Should read: "A FIFO there blocks the open, which no cancellation interrupts, so the history run never ends and no later run starts; a restart does not help while the entry is there, since the first history run blocks again. A device that never ends fills the memory."

2. **minor: the new *State file* bullet must not include directories.** The plan asks it to say "what counts as not regular (after following links)". By file type a directory, or a link to one, is not regular either, but neither reaches the new check, because `File.Exists` returns false for both (probed). A directory at `state.json` therefore reads as "no mark" with nothing logged, and the write fails in `File.Move` (probed: `IOException`, "Is a directory"). A link to a directory is replaced by the write (probed). It is minor because the behavior is unchanged and visible as a failed run. Instruction for the Dev: in `docs/areas/sync-pipeline.md`, *State file*, name the entries the bullet covers (a FIFO, a device, a socket, or a link to one). Add one sentence: "A directory of that name is not covered: it reads as a missing file, without a warning, and fails the write of the mark."
