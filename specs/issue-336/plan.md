# Plan: Split the oversized members (RH2008)

Source: Issue #336
Tier: standard — a behavior-preserving restructuring of production code (an extracted method, a new public type) in two security areas; `trivial` names only wording, comments and defaults, so in doubt the higher tier.
Security areas touched: HTTP calls to Plex (`PlexClient`); Dashboard authentication (the endpoint mapping in `Program.cs`, `/health`); build configuration (`.editorconfig`, regenerated: one comment line)

## Problem / root cause

Reihitsu RH2008 (limit 60 lines) fires on `PlexClient.MapMediaItem` (`src/PlexToJellyfinSync.Service/PlexClient.cs:376-455`, 66 lines) and `Program.Main` (`src/PlexToJellyfinSync/Program.cs:24-117`, 61 lines). The baseline keeps the rule at `suggestion`, so only the *Analyzer gate* reports it, and `DOTNET_RULES_PENDING` carries `"RH2008": "#336"` (`.squad/tools/squad_settings.py:26-28`).

## Verified facts

| # | Claim | Evidence | Status |
| - | ----- | -------- | ------ |
| 1 | RH2008 counts the non-blank, non-comment lines between a member's body braces | Counting so gives exactly 66 for `MapMediaItem` (378-454) and 61 for `Main` (26-116, its three `//` lines and two `#pragma` lines left out); the issue's figures | confirmed |
| 2 | The offending `PlexClient` member is `MapMediaItem`; no other member of either file is near 60 | Read of both files; next largest `GetHistorySinceAsync` ~30 | confirmed |
| 3 | Lines 416-452 of `PlexClient.cs` (duration, genres, premiered, season/episode numbers, watch state) count 33 lines and use no instance member | Read | confirmed |
| 4 | The `/health` mapping (`Program.cs:83-97`) counts 14 lines | Read | confirmed |
| 5 | Removing the pending entry changes no severity: the baseline already sets RH2008 to `suggestion`; `dotnet-rules.py` only drops the `# pending: #336` line from `.editorconfig` | `.squad/dotnet-rules.editorconfig:247`, `.editorconfig:262-263`, `dotnet-rules.py:25-37` | confirmed |
| 6 | No other member in the solution, tests included, breaks RH2008 | to verify: the *Analyzer gate*'s list of rules with a diagnostic anywhere and no pending entry does not name RH2008 (Code Officer, step 7); the issue lists two | unverified |
| 7 | No unit test runs `Program.Main`; `/health`'s JSON fields are fixed in `docs/areas/dashboard-and-auth.md:24-26` | Search of `tests/` | confirmed |
| 8 | No existing test maps a `season` item (the `kind == MediaKind.Season` arm) | Search of `PlexClientTests.cs` and `TestData/` | confirmed |
| 9 | `LoginEndpoints` handlers are already mapped as static method groups whose service parameters bind from DI | `Program.cs:109-113` | confirmed |

## Acceptance criteria

- AC1: `PlexClient` has no member over the RH2008 limit, and `GetMediaItemAsync`, `GetEpisodesAsync` and `GetLibraryItemsAsync` map every field as before, a season item's `SeasonNumber` from its `index` included.
- AC2: `Program.Main` is within the RH2008 limit, and `/health` answers with the same JSON object: `status` `"ok"`, `plexConnected`, `isRunning`, `lastPollAt`, `lastReconcileAt`, `errors` from the status snapshot.
- AC3: `DOTNET_RULES_PENDING` holds no `RH2008` entry, `python3 .squad/tools/dotnet-rules.py --check` passes, and the *Analyzer gate* reports RH2008 nowhere in the solution.

## Tests per criterion

| AC | Test(s) | Test file |
| -- | ------- | --------- |
| AC1 | existing `PlexClientTests` unchanged; `PlexClientGetMediaItemMapsSeasonNumberOfSeason` (pin, deferred to step 6); RH2008: `check:` *Analyzer gate*, Code Officer | `tests/PlexToJellyfinSync.Tests/PlexClientTests.cs` |
| AC2 | `HealthEndpointHandleGetHealthWritesSnapshotAsJson` (step 5, fails on the skeleton); RH2008: `check:` *Analyzer gate*, Code Officer | `tests/PlexToJellyfinSync.Tests/HealthEndpointTests.cs` |
| AC3 | `check:` `dotnet-rules.py --check` and the *Analyzer gate*'s solution-wide rule list, Code Officer, step 7 | — |

`HealthEndpointHandleGetHealthWritesSnapshotAsJson`: a `FakeSyncStatusProvider` snapshot with distinct non-default values, the result executed into a `DefaultHttpContext` (request services with `AddLogging()`, as `LoginEndpointsTests.CreateRequestServices`), the body parsed with `JsonDocument`: exactly the six properties, each value asserted. The season pin passes today (a pin, `routing.md` step 5), so it is written in step 6; the Tester adds there whatever further pins the *Coverage gate* needs for the branch conditions of the moved block.

## Approach

1. `PlexClient`: move lines 416-452 verbatim (same indentation) into `private static void MapDetails(PlexMetadata metadata, MediaKind kind, MediaItem item)` in `#region Static methods` (after `ParseUniqueIds`), XML-documented. `MapMediaItem` calls `MapDetails(metadata, kind, item);` before `return item;` — 34 lines after, `MapDetails` 33. No statement changes order or text.
2. New `src/PlexToJellyfinSync/HealthEndpoint.cs`: `public static class HealthEndpoint` (`#region Static methods`), whose `HandleGetHealth` holds lines 86-96 verbatim. `Program.cs` maps `app.MapGet("/health", HealthEndpoint.HandleGetHealth);` at the same position, so the middleware order is untouched — `Main` 48 lines. Same pattern as `LoginEndpoints` (fact 9); the security-headers middleware and everything else in `Main` stay as they are.
3. Once the code is green, the Dev reports and the orchestrator writes `DOTNET_RULES_PENDING = {}` in `.squad/tools/squad_settings.py` and runs `python3 .squad/tools/dotnet-rules.py` (members may not write under `.squad/`).

No new user-visible output.

Early draft PR: no — no CI-only criterion; every check runs locally.

## Options considered

- Private static helpers inside `Program` (`ConfigureServices`, `ConfigurePipeline`): lost — the moved lines count as changed code no test can reach, failing the *Coverage gate* or needing a coverage exclusion for startup glue.
- Extract the security-headers middleware instead of `/health`: saves only 4 lines (57, no headroom) and moves a security control's code for no gain.
- Split `MapMediaItem` into several small helpers (genres, premiered, numbering): more signatures and diff for the same result.

## Affected projects and types

| Project | Type / file | Change |
| ------- | ----------- | ------ |
| `PlexToJellyfinSync.Service` | `PlexClient.cs` | `MapDetails` extracted |
| `PlexToJellyfinSync` | `HealthEndpoint.cs` (new), `Program.cs` | `/health` handler moved |
| — | `.squad/tools/squad_settings.py`, `.editorconfig` | pending entry removed, regenerated |

## Signatures (for the Dev's skeleton)

- `public static class HealthEndpoint` (namespace `PlexToJellyfinSync`)
- `public static IResult HandleGetHealth(ISyncStatusProvider status)`

`MapDetails` is private (*Approach*). The skeleton leaves `Program.cs` mapping its lambda; step 6 switches it.

## Test files

`tests/PlexToJellyfinSync.Tests/HealthEndpointTests.cs` (new), `tests/PlexToJellyfinSync.Tests/PlexClientTests.cs`.

Existing call sites of a changed signature: none (`MapMediaItem` is private, `Main` untested).

Files no unit test can cover: none new; the one changed line in `Program.cs` stays uncovered, within the aggregate gate.

## Areas

- `docs/areas/dashboard-and-auth.md` (1829 words, +4): line 32 names `src/PlexToJellyfinSync/HealthEndpoint.cs` beside `Program.cs` as implementing the routes. No behavior changes.

## Documentation updates

- `docs/areas/dashboard-and-auth.md`: as *Areas* (Dev).
- `docs/ARCHITECTURE.md` (*Web host & dashboard*, the `Program.cs` bullet): `/health`'s answer is built by `HealthEndpoint` (Dev).
- No changelog exists; README and configuration unaffected.

## Architecture check

No guarantee of `.squad/project.md` is touched: `/health` stays mapped always, unauthenticated, at the same pipeline position with the same fields; the Plex key validation, length caps and file-path sanitizing in `MapMediaItem` run before the extracted call, unchanged.

## Security considerations

- [x] no limits added or changed (the existing caps stay in `MapMediaItem`).
- [x] none: no new exception path; `HandleGetHealth` throws only what `GetSnapshot` throws today.

## Decision records

- none: no decision beyond the obvious fix

## Out of scope / follow-ups

- RH2009 and other pending rules; any further RH2008 hit fact 6 finds is fixed here (AC3), not deferred.
