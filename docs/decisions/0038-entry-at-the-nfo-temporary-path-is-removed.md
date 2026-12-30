# 0038: An existing entry at a temporary path is removed, never opened

- **Status:** Accepted
- **Date:** 2026-12-30
- **Area:** Path mapping and NFO
- **Source:** Issue #325, issue #355
- **Supersedes:** —

## Context

Every NFO write goes through the sibling `<target>.tmp`, a predictable name in folders other programs and users also
write to. The file was opened with "create or truncate", which uses whatever already stands there. A FIFO blocks the open for
good, with the consequences [0036](0036-non-regular-nfo-target-is-skipped.md) describes for a target. A symbolic link
makes the write truncate and fill the file it points to, also outside the configured local roots, and the rename then
installs the link itself as the target. An ordinary leftover of an aborted run passes its file mode on to the new NFO.

The state file is written the same way through `state.json.tmp`, with the same defect: there a FIFO stops the history
run for good, and a link redirects the mark into another file and becomes `state.json`.

## Options considered

1. **Remove the entry, then create the file only if nothing is there** — covers every file type on every platform
   without a type check, and still clears a leftover of an aborted run; the name belongs to the application, so
   a foreign file of that name is lost, as it was before.
2. **Skip the item when the entry is not a regular file, like a target (0036)** — needs the type check without
   following links, protects Linux only, and one stray entry keeps its item from ever being written.
3. **Create only if nothing is there, without removing** — a leftover of an aborted run blocks its item until someone
   deletes it by hand.
4. **A random temporary name per write** — never meets an existing entry, also not one of a second instance, but
   every aborted run leaves another file in the media folders that nothing cleans up.

## Decision

Option 1: the entry at the temporary path is removed without following it, and the temporary file is then created
exclusively; an entry that cannot be removed fails the write. This holds for NFO files and
the state file; the rules are stated in [Path mapping and NFO](../areas/path-mapping-and-nfo.md#atomic-replace) and
[Sync pipeline](../areas/sync-pipeline.md#state-file).

## Consequences

- A FIFO, link, socket or device at the temporary path neither blocks a write nor redirects it, on any platform.
- An entry that appears between the removal and the creation fails that one write instead of being opened; an item is
  tried again on its next write, a mark by the next history run.
- A directory at the temporary path still fails the write: it is not removed, because it may hold a user's files.
- Two instances on one volume can remove each other's temporary file, so one can install the other's unfinished file.
  Before, the exclusive open refused a second writer while the first was still writing, so this could happen only between closing the file and the rename; now it can happen during the whole write. Such a setup stays uncoordinated.
- Links in the folders above the target are still followed ([0004](0004-unmapped-paths-are-skipped.md)).
