# Spec: Avoid redundant string allocations when external ids are parsed

Source: Issue #16
Status: Draft

## Problem

For every item read from Plex, each external id (`imdb://tt0113277?lang=en`) is split into a type and a value, which
become a `uniqueid` element in a new `.nfo` file. Any string created only to be thrown away adds work for the garbage
collector, once per id of every item whose answer from Plex lists external ids.

The issue's snippet and line numbers are outdated; the code on `main` (`PlexClient.ParseUniqueIds`) does this today:

- One type string and one value string per id. Both are part of the result, so neither is avoidable.
- One extra string only for an id with a query part (`?…`): the value is first copied with its query part, then
  copied again without it. This is the only throw-away string; an id without a query part has none.

The gain is therefore smaller than the issue's "Medium": one short string per id with a query part. The Plex samples in
`tests/PlexToJellyfinSync.Tests/TestData/Plex/` contain no such id in the `Guid` list.

## Scenarios

- S1: Given an item with the external ids `imdb://tt0113277?lang=en` and `tmdb://949`, when it is read from Plex, then
  it has the ids `imdb` / `tt0113277` (the default) and `tmdb` / `949`, exactly as before, and no intermediate string
  is created for the query part.

## Errors and edge cases

All of these behave as they do today; the change must not alter them.

- E1: An id without `://`, or with nothing before it (`broken`, `://949`), is dropped. The first id that is kept is the
  default one, even when a dropped id precedes it.
- E2: An id with nothing between `://` and the end or the `?` (`imdb://`, `imdb://?lang=en`) is kept with an empty
  value.
- E3: Only the first `://` separates type and value, and only the first `?` after it ends the value:
  `a?b://c://d?e?f` gives type `a?b` and value `c://d`.
- E4: A missing or empty list gives no ids; a `null` element or an element without an id is ignored.

## Non-functional requirements

- N1: Per kept id, parsing creates no string other than its final type and its final value.
- N2: No new setting, log line or dependency, and no change to the `.nfo` output.

## Acceptance criteria

- AC1: The ids of an item (type, value, order, default flag) are the same as before the change for every input named
  in S1 and E1 to E4, so the `.nfo` output does not change (S1, E1, E2, E3, E4, N2).
- AC2: For an id with a query part, the value is created once, already without the query part; the value including the
  query part is never created as a string (S1, N1).

## Out of scope

- Reusing type strings such as `imdb` across items, and allocations other than the strings of N1 (the result list, the
  `UniqueId` objects, the JSON the ids are read from).
- Changing which ids are accepted, or validating type and value.

## Open questions

- Does the problem still exist, given the outdated snippet? Answered: yes, but only for ids with a query part (from
  the code, see *Problem*).

## Area documents

None changes: no behavior a user can see changes. `docs/areas/path-mapping-and-nfo.md` keeps describing the `uniqueid`
elements as it does now.

## Challenge notes

Spec challenge, issue #16, `/home/user/PlexToJellyfinSync/specs/feature-16-parse-unique-ids-allocations/spec.md`

The spec's factual claims hold. I read the code and ran no tests or measurements.
- **Problem:** `src/PlexToJellyfinSync.Service/PlexClient.cs:141-177` makes one throw-away string, and only for an id with a `?` part.
- **E1 to E4:** they match that code, including `a?b://c://d?e?f`.
- **Scope:** `ParseUniqueIds` has one caller (`PlexClient.cs:461`), and I found no sibling path.

Minor objections, as instructions:

1. **minor, changes AC2.** AC2 does not say how it is verified, and a build that changes nothing passes every assertion on type, value, order and default flag.
   - **Evidence:** `PlexClientGetMediaItemMapsUniqueIds` (`tests/PlexToJellyfinSync.Tests/PlexClientTests.cs:862-881`) already covers S1's query case on today's code.
   - **Instruction (Lead):** Name in the plan a check that fails on the current code. It can be an allocation test whose id has a query part large enough for the extra copy to stand out from the rest of the request. Otherwise, make it an explicit `manual:` check by the Reviewer that no string containing the query part is created.
   - **Caution for an allocation test:** tests run in parallel at method level (`tests/PlexToJellyfinSync.Tests/MSTestSettings.cs:1`), so a process-wide allocation counter is noisy. A per-thread counter is valid only if the whole call stays on one thread; I have not checked that. Compare against a baseline input rather than an absolute byte count.
   - **Why minor:** the criterion is right; only its verification is missing.

2. **minor.** The open question is answered "yes, but only for ids with a query part", but nothing in the repository shows that Plex sends such an id in the `Guid` list.
   - **Evidence:** both samples have only plain ids there (`TestData/Plex/metadata-movie.json:134-144`, `metadata-episode.json:137-147`). The only `Guid` list entry with a query is the hand-written JSON at `PlexClientTests.cs:81`. The other `?lang=en` example, `PlexMetadataDeserializationTests.cs:25`, is the lowercase legacy `guid`, which `ParseUniqueIds` does not read.
   - **Instruction (Lead):** Add to *Problem* and the answer: "No sample shows Plex sending such an id in the `Guid` list, so the saving on a real server may be zero." Do not claim a measurable gain or lower GC pressure in the PR description.
   - **Why minor:** the owner asked for this change and it is harmless, so this corrects the stated benefit, not what is built.

3. **minor.** AC1's "same as before" is only partly pinned by existing tests.
   - **Evidence:** `PlexClientTests.cs:862-881` does not assert the second id's value (`949`). I found no `PlexClient` test for `://949`, a dropped id before the first kept one, the empty values of E2, or the repeated separators of E3.
   - **Instruction (Lead, Tester):** Have the plan name tests for these E1 to E3 inputs with their expected type, value and default flag. They pass on today's code, so mark them as deferred to step 6, not as failing-first tests. E3 matters most: a rewrite that looks for `?` from the start of the id, not after the separator, breaks on `a?b://…`.
   - **Why minor:** the spec already lists the inputs and results.
