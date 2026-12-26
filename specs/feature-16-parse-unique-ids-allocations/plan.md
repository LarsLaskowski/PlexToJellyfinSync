# Plan: Avoid redundant string allocations when external ids are parsed

Source: Issue #16 | [spec.md](spec.md)
Tier: trivial — an equivalent rewrite inside one private method; no output, behavior or control flow a caller sees changes.
Security areas touched: HTTP calls to Plex (`PlexClient` parses untrusted JSON values)

## Problem / root cause

See [spec.md](spec.md), *Problem*.

## Verified facts

| # | Claim | Evidence | Status |
| - | ----- | -------- | ------ |
| 1 | An id with a query part creates one throw-away string, other ids none | `PlexClient.ParseUniqueIds`: `id[(separatorIndex + 3)..]`, then `value[..queryIndex]` | confirmed |
| 2 | `ParseUniqueIds` is private with one caller, `MapMediaItem` | search of `src/` | confirmed |
| 3 | With `StubHttpMessageHandler`, `GetMediaItemAsync` completes synchronously, so a per-thread allocation counter covers the whole call | probe in a scratch worktree: the returned task was completed in all 24 calls | confirmed |
| 4 | The extra copy is measurable on today's code | same probe, 32768 filler characters: 201840 bytes with a query part, 136040 for a dropped id of about the same length; the first call of the process is far higher (634352) | confirmed |
| 5 | Neither changed file carries an analyzer diagnostic today | *Analyzer gate* in a scratch worktree with one word changed in each file: 0 diagnostics | confirmed |

## Tests per criterion

| AC | Test(s) | Test file |
| -- | ------- | --------- |
| AC1 | `PlexClientGetMediaItemMapsUniqueIds` (existing, extended), `PlexClientGetMediaItemDroppedIdFirstMakesFirstKeptIdDefault`, `PlexClientGetMediaItemSplitsIdAtFirstSeparators`, `PlexClientGetMediaItemWithoutUsableIdsHasNoUniqueIds`, `PlexClientGetMediaItemSkipsNullGenreAndGuidElements` (existing) | `tests/PlexToJellyfinSync.Tests/PlexClientTests.cs` |
| AC2 | `PlexClientGetMediaItemIdWithQueryCreatesNoIntermediateString` | `tests/PlexToJellyfinSync.Tests/PlexClientTests.cs` |

Cases:

- **AC2, written first, fails on today's code.** Filler of 32768 characters. Measured id: `imdb://tt0113277?` + filler;
  baseline id: `x?lang=` + filler, which is dropped. For each, call `GetMediaItemAsync` several times, reading
  `GC.GetAllocatedBytesForCurrentThread()` right before the call and right after it returns, before any `await`; assert
  that the returned task is already completed, and take the **minimum** of the runs (a first call or a cold buffer
  pool allocates more). Assert that the measured minimum exceeds the baseline minimum by less than the filler's
  character count in bytes (32768); today it exceeds it by about 65800. Also assert the value `tt0113277`.
- **AC1, written in step 6; they pass on today's code.**
  - `…MapsUniqueIds`: add the assertion that the second value is `949`, and the category `AC1`.
  - `…DroppedIdFirstMakesFirstKeptIdDefault`: `broken`, `://949`, `tmdb://949` give one id, `tmdb` / `949`, default.
  - `…SplitsIdAtFirstSeparators`, one data row each, every id the default one: `imdb://` and `imdb://?lang=en` give
    `imdb` with an empty value; `a?b://c://d?e?f` gives `a?b` / `c://d`. The last row fails a rewrite that searches
    for `?` from the start of the id.
  - `…WithoutUsableIdsHasNoUniqueIds`, one data row each: no `Guid` property, `"Guid":[]`, `"Guid":[{}]`.
  - `…SkipsNullGenreAndGuidElements`: only the category `AC1` is added.

## Approach

In the `Select` lambda of `ParseUniqueIds`, take the part after the separator as a span, `id.AsSpan(separatorIndex + 3)`,
search `?` in that span, shorten the span when one is found, and call `ToString()` once when `Value` is set. `type`,
the filter, the order and the default flag stay as they are. The method gains no line.

The pull request states what changed and that only ids with a query part are affected; it claims no measurable gain.

Early draft PR: no

## Affected projects and types

| Project | Type / file | Change |
| ------- | ----------- | ------ |
| `PlexToJellyfinSync.Service` | `PlexClient.cs`, `ParseUniqueIds` | value cut as a span, one string created |
| `PlexToJellyfinSync.Tests` | `PlexClientTests.cs` | tests above |

## Signatures (for the Dev's skeleton)

none

## Test files

`tests/PlexToJellyfinSync.Tests/PlexClientTests.cs`. Call sites of a changed signature: none. Files no unit test can
cover: none.

## Areas

none (no change in behavior)

## Documentation updates

none: no document describes how the ids are split, and the project keeps no changelog file.

## Architecture check

No guarantee is touched: the `uniqueid` elements of a new `.nfo` file keep their content.

## Security considerations

- [x] Limits on parsed input: no limits added or changed. The span never outlives the lambda, and its bounds follow
  from the filter, which keeps only ids that contain `://`.
- [x] Exceptions that can reach a user-visible message: none added.

## Decision records

- none: no decision beyond the obvious fix

## Out of scope / follow-ups

- Library and episode listings are requested without `includeGuids=1`. Whether Plex then leaves out the `Guid` list is
  unverified and needs a real server; a separate issue, not part of this change.
