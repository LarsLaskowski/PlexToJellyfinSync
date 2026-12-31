# 0039: A state file that is not a regular file means "no mark" and is not opened

- **Status:** Proposed
- **Date:** 2026-12-31
- **Area:** Sync pipeline
- **Source:** Issue #358
- **Supersedes:** —

## Context

`StateStore` opens whatever stands at `state.json`. A FIFO there blocks the open, which no cancellation interrupts, so
the history run never ends and no later run starts; a restart does not help while the entry is there, since the first
history run blocks again. A device that never ends fills the memory. [0036](0036-non-regular-nfo-target-is-skipped.md) settled how a file type is checked and why on Linux
only; open was what the state store does with the answer. An NFO target can be skipped, but a history run needs an
answer to "which mark", and the file belongs to the application, not to the user's media. "No mark" is the safe state
of [0027](0027-state-file-schema-version.md): the run seeds the mark and the full reconcile covers the gap.

## Options considered

1. **Warn, read it as "no mark", leave the entry to the next write** — the treatment of every other read error; the
   write replaces the entry by a rename, so the store recovers by itself.
2. **Move the entry aside, like a corrupt or unsupported file** — those are kept for their content; a FIFO, socket or
   device has none, and the warning already names the path.
3. **Fail the history run until the operator removes the entry** — no foreign entry is replaced, but the mark is lost
   either way and history stays unprocessed until someone notices.
4. **A size bound on the read, as for NFO files ([0032](0032-existing-nfo-size-bound.md)), instead of or beside the
   check** — alone it does not help with an open that never returns. Beside it, it would only add a limit for a huge
   regular file in the application's own directory, which is not reported and which the runtime refuses from
   2 GB on.

## Decision

Option 1: on Linux, a state file whose file type, after following symbolic links, is not a regular file is not opened;
it is logged as a warning and read as "no mark", and the next write replaces it without taking over its file mode. The
rules are stated in [Sync pipeline](../areas/sync-pipeline.md#state-file).

## Consequences

- A FIFO, device or socket at `state.json` costs the mark once instead of stopping the synchronization.
- The entry itself is lost with the next write. A link to a device is replaced, the device is not touched.
- The file mode is not taken over because a device is typically writable by everyone, which the new state file must
  not become.
- A type that cannot be read is a read error like any other, and it fails the write of the mark. On a host that refuses
  the file-type call every history run that finds a state file therefore fails visibly; NFO updates already fail there (0036).
- As in 0036, other systems are not protected, and an entry exchanged between the check and the open is not caught.
