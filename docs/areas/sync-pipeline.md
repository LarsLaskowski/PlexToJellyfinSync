# Sync pipeline

## Scope

When the application reads the watch state from Plex and when it hands an item to the NFO writer: the polling
cadence, the incremental history run with its persisted high-water mark, the full reconcile, the restriction to
the Plex owner, the requests made to Plex, the parallelism, the season and series aggregation rule, the isolation
of failures and the run status the application reports. Operators rely on it to know when a change in Plex reaches
the `.nfo` files and what a failure costs; the dashboard and `/health` rely on the status it maintains.

## Behavior

### Polling and schedule

- The application only polls Plex; it receives no webhooks and offers Plex no endpoint to call.
- On startup it runs one full reconcile. It then repeats a cycle: wait `Sync:PollIntervalSeconds`, run the
  incremental history run, and run a full reconcile when at least `Sync:FullReconcileIntervalHours` have passed
  since the previous reconcile ended.
- The wait starts when the previous run has ended, so the time between two history runs is the interval plus the
  duration of the run before it. A due reconcile starts right after the history run of the cycle in which it
  became due.
- Runs never overlap: a history run and a reconcile are never in progress at the same time, and a run never
  starts while the previous one is still in progress.
- The reconcile interval is measured from the end of the previous reconcile, whether that reconcile succeeded or
  failed; a failed reconcile is not retried before the interval has passed again.
- Defaults and allowed ranges of both intervals are in [Configuration](configuration.md).

### Incremental history run

- The history run reads the persisted high-water mark — the newest viewed-at time already processed — and asks
  Plex for the owner's history entries viewed strictly after it.
- Without a mark (the first start, or any case under *State file* below that yields no mark), the run sets the
  mark to the current time of the application host, processes no history entry and makes no request to Plex.
  Plays before that moment reach the `.nfo` files only through a full reconcile.
- History is read newest first in pages of 500 entries. Paging stops at the first page that contains an entry at
  or before the mark, at a page shorter than 500 entries, at an empty page, or at a page whose first entry equals
  the first entry of the previous page (logged as a warning, see *Limits and errors*).
- An entry without a viewed-at time or without a rating key is ignored. An entry without an account id counts as
  the owner's. An entry of the owner newer than the mark whose rating key is not a valid Plex key (see *What is
  read from Plex*) is ignored with the warning `Skipping a Plex history entry with an invalid rating key`, without
  the key in the text; it does not advance the mark, and one at or before the mark still ends the paging.
- The entries are processed one after another, oldest first. For each entry the item is read from Plex
  individually and handed to the NFO writer; an entry played several times is processed once per play.
- When `Plex:Libraries` lists library keys, an entry whose library section key is not listed (compared exactly)
  or that carries none is skipped before its item is read: it is not requested, written or counted, and adds no
  show to the aggregates. An empty list processes every entry, one without a library included.
- Only movies and episodes are written and counted: an item of any other kind (a season, a series, an unknown
  type) is skipped after it is read. NFO files that earlier versions wrote for such items are left untouched and
  can be deleted by hand.
- Both skips are logged at debug level and still advance the mark.
- After the entries, the season and series aggregates are written for every show of which an episode was
  processed (see *Season and series aggregates*), then the mark is set to the newest viewed-at time among the
  entries, if that is newer than the stored mark.
- The mark advances past an entry whose item failed to process; that item's watch state reaches its `.nfo` file
  only through the next full reconcile.

### Full reconcile

- A reconcile lists the Plex libraries and processes every movie library and every show library; libraries of
  any other kind are ignored. When `Plex:Libraries` lists library keys, only libraries whose key is listed are
  processed; an empty list means all libraries (the history run applies the same filter, see
  *Incremental history run*). A library without a key is ignored; one whose key is not a valid Plex key (see
  *What is read from Plex*) is ignored with the warning `Skipping a Plex library with an invalid key`.
- In a movie library every movie is handed to the NFO writer, regardless of its watch state. In a show library
  every episode of every show is handed to the NFO writer, followed by the show's season and series aggregates
  when they are enabled.
- Library contents and the episodes of a show are read page by page, 200 items per page. A further page of a
  library's contents is requested only after the items of the pages before it have been processed, so a change in
  Plex during a long reconcile may be seen by one page and missed by another until the next reconcile; the
  episodes of a show are all listed before the first of them is written.
- The reconcile is the catch-up path: it writes changes that produce no history entry (for example an item marked
  watched by hand) and the items whose processing failed in an earlier run.

### Owner only

- Only the Plex server owner's watch state is synchronized; the history request asks for the owner's account,
  and an entry of another account is dropped.
- The owner's account id is `Plex:OwnerAccountId` when it is set. Otherwise it is resolved from the Plex account
  list as the lowest positive account id. When that request fails (except with `401` or `403`) or its answer
  cannot be read, a warning is logged and the id `1` is used; an answer that holds no account with a positive id
  (a `null` element counts as an account without one) also yields `1`, with the warning `Could not auto-detect the
  Plex owner account id: the account list contains no account with a positive id, defaulting to 1 (set
  Plex:OwnerAccountId to choose the owner)`.
- A `401` or `403` answer or a timeout while resolving the owner is not replaced by the fallback: the run fails
  (see *Limits and errors*) and the owner is resolved again on the next run.
- The resolved id is kept for the following runs until a run fails; after a failed run it is resolved again,
  so a fallback id resolved during a failing run is not kept.
- The run that only sets a missing mark resolves no owner.
- The watch values written for an item (watched, play count, last played) are the values Plex reports for that
  item to the requests made with `Plex:Token`; the application does not filter them by account.

### What is read from Plex

- Every request goes to `Plex:BaseUrl`, asks for JSON and carries the `X-Plex-Token` header when `Plex:Token` is
  set; whether the token is required is in [Configuration](configuration.md).
- Every request times out after 30 seconds. An answer with a status other than success counts as a failed
  request.
- An item counts as watched when its Plex view count is greater than zero; its play count is the view count
  (`0` when absent); its last-played time is Plex's last-viewed time, absent when Plex reports none or a value
  of zero or less.
- A Plex key (an item's, a show's or a history entry's rating key, a library's key) is valid when it has 1 to 64
  characters, each an ASCII letter, an ASCII digit, `-` or `_`; every other character, including `/`, `\`, `.`,
  `?`, `#`, `%` and non-ASCII ones, makes it invalid. An item whose rating key is missing or invalid is skipped
  with a warning. An episode's reference to its show that fails the same rule is dropped with a warning, so the
  episode contributes to no aggregate in a history run.
- No request is made with a key that fails the rule: reading an item, a show's episodes or a library's items with
  such a key fails before the request is sent, with the message `The key is not a valid Plex key`, which does not
  contain the key. See [decision 0025](../decisions/0025-plex-keys-allow-listed-before-request-paths.md).
- A `null` element in a list of a Plex answer — accounts, libraries, history entries, library or episode items, an
  item's genres, external ids, media or parts — is handled like an element of that list without any field: an
  account without a positive id, a library without a key, a history entry without viewed-at time and rating key, an
  item without a rating key (skipped with the warning above). For the paging rules it still counts as an entry of
  its page.
- A file path longer than 4096 characters or containing a character that is not allowed in a path (on Linux, the
  NUL character) is treated as missing, with a warning; an item without a file path is not written (see
  [Path mapping and NFO](path-mapping-and-nfo.md)).
- Title, original title, sort title, studio and show title are cut to 512 characters, the plot to 4000
  characters, never inside a surrogate pair.

### Parallelism

- Up to `Sync:LibraryReconcileParallelism` libraries are reconciled at the same time.
- Within a library, movies and shows are processed one at a time. The episodes of one show are written with up to
  `Sync:EpisodeReconcileParallelism` writes at the same time.
- Episodes that share one file (a multi-episode file) are written one after another, never concurrently with each
  other.
- History entries and the shows whose aggregates a history run writes are processed one at a time.
- Minimums and defaults of both parallelism settings are in [Configuration](configuration.md).

### Season and series aggregates

- Aggregates are written only while `Sync:WriteSeriesSeasonAggregates` is `true`, after a history run (for the
  shows it touched) and in a reconcile (for every show of a show library).
- An aggregate counts only the show's episodes that have a file path and a matching path mapping. A show without
  such an episode gets no aggregate.
- In a history run the episodes of each touched show are listed from Plex again, so the aggregate reflects every
  episode of the show, not only the played ones. In a reconcile the aggregate uses the same episode listing as
  the episode writes of that show.
- A season aggregate covers the counted episodes with the same season number; a series aggregate covers all
  counted episodes of the show.
- An aggregate is watched only when every counted episode is watched. Its play count is then `1` and its last
  played time is the newest last-played time of its episodes; otherwise it is unwatched, with play count `0` and
  no last-played time.
- The season aggregate is written in the directory of the season's first counted episode, the series aggregate in
  the parent of the directory of the show's first counted episode. The series aggregate takes the show's
  metadata from Plex; when Plex returns none, it uses the show title of the first counted episode. The file
  names, the root check and what changes in an existing file are in
  [Path mapping and NFO](path-mapping-and-nfo.md).

### State file

- The high-water mark is the only persisted state. It is kept in the file `state.json` in the directory
  `State:Directory`, as a JSON document with two values: `SchemaVersion`, the number of the file's format
  (currently `1`), and `HighWaterMark`, the mark, e.g.
  `{ "SchemaVersion": 1, "HighWaterMark": "2026-02-03T04:05:06+00:00" }` (written indented); the directory is
  created when it is missing. Every write produces exactly these two values, `SchemaVersion` first, whatever
  file it replaces; other values found in the file are ignored when it is read and dropped when it is next
  written.
- Value names are matched case-sensitively: a differently cased name, such as `schemaversion`, is an unknown
  value and ignored. When a name occurs more than once, the last occurrence counts.
- The version rule: a file without `SchemaVersion`, or with `SchemaVersion` `null`, is a version-1 file (the
  format of the releases before the version was written); its mark is used and the next write adds the version.
  `SchemaVersion` `1` is the supported version. Any other JSON integer literal in the 32-bit integer range (a
  newer release's file after a downgrade, or a hand-edited `0` or `-1`) is an unsupported version, described
  below. A `SchemaVersion` that is not such a literal — a string such as `"1"`, a number with a fraction or an
  exponent such as `1.0` or `1e0`, a boolean, an object, a number outside the 32-bit range — makes the file one
  that cannot be parsed.
- The file is replaced atomically: the new content is written to `state.json.tmp` in the same directory and
  then moved over `state.json`, keeping the existing file's Unix file mode (on Linux only a regular file's).
  An existing entry at `state.json.tmp`
  (a leftover file, a FIFO, a symbolic link) is removed, never opened, and what a link points to is not touched;
  the file is then created only if nothing is there. A directory of that name is not removed and fails the write.
  A failed write — removing that entry, creating or serializing the temporary file, checking the file type,
  copying the file mode or the move — deletes the temporary file when possible and leaves `state.json` unchanged.
- Reads and writes of the file are serialized within the process. There is no coordination with a second instance
  on the same directory: it can remove the first one's temporary file, so an unfinished file can become
  `state.json`.
- A missing file, a file holding JSON `null`, or a file of a supported version without a mark (or with a
  `null` one) means "no mark"; nothing is logged and the file is not moved.
- A file that cannot be parsed is moved to `state.json.corrupt` (replacing an earlier one) when that move
  succeeds, and an error is logged either way, with the parse failure attached; the run continues with "no
  mark". The error reads `State file <path> is corrupt, preserved as <path>.corrupt; starting fresh with no
  high-water mark` after the move and `State file <path> is corrupt and could not be preserved; starting fresh
  with no high-water mark` when the move failed, `<path>` being the full path of `state.json`. A file that could
  not be moved is overwritten when the next mark is written; until then every read, including the one that
  write makes first, tries the move again and logs the second error again while the move keeps failing.
- A file of an unsupported version is not interpreted, and a mark it carries is not used: it is moved to
  `state.json.unsupported` (replacing an earlier one) when that move succeeds, and an error is logged either
  way, without an attached exception; the run continues with "no mark". The error reads `State file <path> has
  unsupported schema version <version>, preserved as <path>.unsupported; starting fresh with no high-water mark`
  after the move and `State file <path> has unsupported schema version <version> and could not be preserved;
  starting fresh with no high-water mark` when the move failed, `<path>` being the full path of `state.json`
  and `<version>` the number read. As for a file that cannot be parsed, a file that could not be moved is
  overwritten when the next mark is written; until then every read, including the one that write makes first,
  tries the move again and logs the second error again while the move keeps failing.
- On Linux, a FIFO, device or socket at `state.json`, or a link to one, is not opened or moved: it means "no mark",
  with the warning `State file <path> is not a regular file; starting fresh with no high-water mark` on every read.
  The next successful write replaces it with a file that has the mode of a new one. A directory of that name is not
  covered: it reads as a missing file, without a warning, and fails the write of the mark. An entry exchanged
  between check and open is not caught.
- Any other read error is logged as the warning `Could not read state file <path>, starting fresh`, with the
  read failure attached, and treated as "no mark"; the file is not moved. A file type that cannot be read (a
  dangling link; a host refusing the file-type call) belongs here and also fails the write of the mark.
- In every "no mark" case — a missing file or one without a mark, a file that cannot be parsed, a file of an
  unsupported version, an entry that is not a regular file, any other read error — the next history run sets the
  mark to the current time and processes nothing, so plays between the lost mark and that moment reach the `.nfo`
  files only through the next full reconcile. If writing the mark fails, that run fails instead.

### Run status

The application keeps one in-memory status, reset when the process starts. Its values, as the dashboard and
`/health` show them (see [Dashboard and auth](dashboard-and-auth.md) for where and to whom):

| Value | Meaning |
| ----- | ------- |
| `plexConnected` | `true` once a reconcile's library list or a history run's history request succeeded; `false` at start and after a run that failed on a request to Plex (see *A failed run*). A run that fails only on writing the mark leaves it unchanged, as do a run that only sets a missing mark (it makes no request to Plex) and a failing item. |
| `isRunning` | `true` while a history run or a reconcile is in progress. |
| `lastPollAt` | End of the last history run that completed without failing, including a run that only set the mark. |
| `lastReconcileAt` | End of the last reconcile that completed without failing. |
| `errors` | Number of failed runs plus failed items and shows since the process started. |
| Next poll | When the next history run is due; set at the start of each wait. |
| High-water mark | The mark after the last run that set it. |
| Items processed | Movies and episodes handed to the NFO writer since the process started; in a history run only items Plex returned. |
| NFO files created / updated | Writes that created or changed a file since the process started. |
| Last error | The message of the most recent failure, of a run or of an item. |
| Started | When the process started. |

## Limits and errors

- **A failed run.** A run fails when a request it cannot do without fails: the owner resolution with `401`,
  `403` or a timeout, the history request (any of its pages), the library list, any page of a library's
  contents, or writing the mark. The run then stops, logs the error `Synchronization run failed`, counts one
  error and records the message as the last error. When the failed request was one to Plex it sets
  `plexConnected` to `false`; a failure to write the mark leaves `plexConnected` as it is, so a history run in
  which Plex answered still reports it as connected. A failed history run leaves
  the mark unchanged, so its entries are read again by the next run. A failed reconcile does not reconcile the
  libraries it has not finished; items written before the failure stay written.
- **A failed item.** A failure while reading or writing one item (a history entry's item, a movie, an episode) or
  while listing a show's episodes or writing its aggregates is isolated: it is logged as the error
  `Processing item <rating key> failed, skipping it`, counted in `errors` and recorded as the last error, and the
  run continues with the next item or show. A per-item request that times out counts as a failed item.
- **The worker never stops on an error.** Any error that reaches the worker is logged and the next cycle runs on
  schedule. Stopping the application cancels the run in progress without counting an error; a history run
  cancelled this way does not advance the mark, so its entries are processed again after the restart.
- **Plex paging that does not advance.** When Plex returns the same first entry for two pages in a row, paging
  stops with the warning `Plex server returned a non-advancing page …` (`… non-advancing history page …` for
  history); the items of the pages read so far are processed. A first entry without a rating key, or a `null` one,
  counts as the same first entry as another such entry, so a repeated page that starts with one stops paging too
  — and so does a different page that starts with one right after a page that also did.
- **A history entry without a library, a non-numeric library id.** While `Plex:Libraries` is set, a history
  entry without a `librarySectionID` is skipped (see *Incremental history run*). A `librarySectionID` that is not
  a number fails whatever Plex response carries it: a history page fails the history run (the mark stays), a page of
  a library's contents fails the reconcile (see *A failed run*), a page of a show's episodes is a failed show, and a
  metadata response is a failed item.
- **Clock and timestamp resolution.** The mark set on a run without a mark comes from the application host's
  clock, the viewed-at times from Plex's; a difference between the two clocks moves the point from which history
  is read. Viewed-at times have a resolution of one second, and an entry viewed exactly at the mark is not read
  again.
- **State directory not writable.** Setting the mark then fails on every history run, so each one fails and
  history reaches the files only through the reconcile. `plexConnected` is not affected by these failures.
- **Status is not persisted.** All counters and times of the run status start again from zero at every start.

## Related decisions

- [`decisions/0001-polling-instead-of-webhooks.md`](../decisions/0001-polling-instead-of-webhooks.md) — Plex is
  polled; no webhooks.
- [`decisions/0002-single-user-plex-owner.md`](../decisions/0002-single-user-plex-owner.md) — only the Plex
  owner's watch state is synchronized.
- [`decisions/0005-incremental-history-plus-full-reconcile.md`](../decisions/0005-incremental-history-plus-full-reconcile.md)
  — a cheap incremental history run plus a periodic full reconcile, seeded to "now" on the first start.
- [`decisions/0006-item-level-error-isolation.md`](../decisions/0006-item-level-error-isolation.md) — a failure
  is isolated per item and never stops the worker.
- [`decisions/0008-named-httpclient-for-singleton-plexclient.md`](../decisions/0008-named-httpclient-for-singleton-plexclient.md)
  — how the long-lived Plex client obtains its HTTP connections.
- [`decisions/0012-worker-reconcile-guard-kept-as-defense-in-depth.md`](../decisions/0012-worker-reconcile-guard-kept-as-defense-in-depth.md)
  — superseded by 0013.
- [`decisions/0013-worker-guards-both-orchestrator-calls.md`](../decisions/0013-worker-guards-both-orchestrator-calls.md)
  — the worker guards both the history run and the reconcile against any error.
- [`decisions/0018-sync-orchestrator-split-into-collaborators.md`](../decisions/0018-sync-orchestrator-split-into-collaborators.md)
  — the pipeline's split into collaborators and the single episode listing per show and run.
- [`decisions/0024-null-elements-in-plex-lists.md`](../decisions/0024-null-elements-in-plex-lists.md) — a `null`
  element of a Plex list is handled like an empty element.
- [`decisions/0025-plex-keys-allow-listed-before-request-paths.md`](../decisions/0025-plex-keys-allow-listed-before-request-paths.md)
  — Plex keys are checked against an allow-list before they reach a request path.
- [`decisions/0027-state-file-schema-version.md`](../decisions/0027-state-file-schema-version.md) — the state
  file records its schema version; a file of an unknown version is set aside, not guessed at.
- [`decisions/0038-entry-at-the-nfo-temporary-path-is-removed.md`](../decisions/0038-entry-at-the-nfo-temporary-path-is-removed.md)
  — an existing entry at a temporary path, the state file's included, is removed, never opened.
- [`decisions/0039-non-regular-state-file-means-no-mark.md`](../decisions/0039-non-regular-state-file-means-no-mark.md)
  — a state file that is not a regular file is not opened and means "no mark".

The rules above are implemented in `src/PlexToJellyfinSync/Worker.cs` and, under
`src/PlexToJellyfinSync.Service/`, in `SyncOrchestrator.cs`, `LibraryReconciler.cs`, `SeriesAggregateWriter.cs`,
`WatchAggregator.cs`, `PlexClient.cs`, `State/StateStore.cs`, `NativeMethods.cs` and `SyncStatusService.cs`.

## Not here

- Where an item's `.nfo` file is, what a write changes in it and how it is written: [Path mapping and
  NFO](path-mapping-and-nfo.md).
- Setting keys, environment variables, defaults, allowed ranges and startup validation, including the volume
  that holds `state.json`: [Configuration](configuration.md).
- How the status is shown, `/health` access and the live log: [Dashboard and auth](dashboard-and-auth.md).
- The components, their responsibilities and how they are wired: [`ARCHITECTURE.md`](../ARCHITECTURE.md#sync-pipeline).