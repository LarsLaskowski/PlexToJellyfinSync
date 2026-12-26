# Tasks: Avoid redundant string allocations when external ids are parsed

Plan: [plan.md](plan.md)

G1 has no new API, so it has no skeleton row.

| # | Group | Task | Files | Criteria | Depends on | Owner | Done |
| - | ----- | ---- | ----- | -------- | ---------- | ----- | ---- |
| 1 | G1 | Write the allocation test; it fails on today's code | `tests/PlexToJellyfinSync.Tests/PlexClientTests.cs` | AC2 | — | Tester | [x] |
| 2 | G1 | Cut the value as a span in `ParseUniqueIds` | `src/PlexToJellyfinSync.Service/PlexClient.cs` | AC1, AC2 | 1 | Dev | [x] |
| 3 | G1 | Write and extend the AC1 tests (mode `coverage`) | `tests/PlexToJellyfinSync.Tests/PlexClientTests.cs` | AC1 | 2 | Tester | [ ] |
