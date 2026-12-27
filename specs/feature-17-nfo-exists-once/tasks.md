# Tasks: Check an existing `movie.nfo` only once per write

Plan: [plan.md](plan.md)

| # | Group | Task | Files | Criteria | Depends on | Owner | Done |
| - | ----- | ---- | ----- | -------- | ---------- | ----- | ---- |
| 1 | G1 | Tests of *Tests per criterion* with the logger callback (no new API, no skeleton) | `tests/PlexToJellyfinSync.Tests/NfoWriterTests.cs`, `tests/PlexToJellyfinSync.Tests/RecordingNfoWriterLogger.cs` | AC1, AC2, AC3, AC4 | — | Tester | [ ] |
| 2 | G1 | Reuse the answer "exists" as in *Approach* | `src/PlexToJellyfinSync.Service/NfoWriter.cs` | AC1, AC2, AC3, AC4 | 1 | Dev | [ ] |
| 3 | G1 | *Documentation updates* | `docs/areas/path-mapping-and-nfo.md`, `docs/ARCHITECTURE.md` | AC1, AC3 | 2 | Dev | [ ] |
