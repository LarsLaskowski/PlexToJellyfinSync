# Spec: Avoid redundant string allocations when external ids are parsed

Source: Issue #16
Status: Approved by Lead

## Problem

For every item read from Plex, each external id (`imdb://tt0113277?lang=en`) is split into a type and a value, which
become a `uniqueid` element in a new `.nfo` file. Any string created only to be thrown away adds work for the garbage
collector, once per id of every item whose answer from Plex lists external ids.

The issue's snippet and line numbers are outdated; the code on `main` (`PlexClient.ParseUniqueIds`) does this today:

- One type string and one value string per id. Both are part of the result, so neither is avoidable.
- One extra string only for an id with a query part (`?…`): the value is first copied with its query part, then
  copied again without it. This is the only throw-away string; an id without a query part has none.

The gain is therefore smaller than the issue's "Medium": one short string per id with a query part. The Plex samples in
`tests/PlexToJellyfinSync.Tests/TestData/Plex/` contain no such id in the `Guid` list. No sample shows
Plex sending such an id in the `Guid` list, so the saving on a real server may be zero.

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
  the code, see *Problem*). No sample shows Plex sending such an id in the `Guid` list, so the saving on a real server
  may be zero.

## Area documents

None changes: no behavior a user can see changes. `docs/areas/path-mapping-and-nfo.md` keeps describing the `uniqueid`
elements as it does now.

## Challenge

The spec challenge raised three minor objections and confirmed the spec's claims about the code.

1. AC2 names no check that fails on today's code: accepted. The plan names an allocation test that compares against a
   baseline input on one thread; a probe on today's code showed the extra copy clearly (`plan.md`, *Verified facts*).
   AC2's wording is unchanged.
2. No evidence that Plex sends an id with a query part in the `Guid` list: accepted. *Problem* and *Open questions* say
   so, and the pull request claims no measurable gain (`plan.md`, *Approach*).
3. AC1 is only partly pinned by existing tests: accepted. The plan names tests for E1 to E4 and the missing value
   `949`; they pass on today's code, so they are written in step 6.
