# How to create Unit Tests for PlexToJellyfinSync

## Overview

This document describes how unit tests are written in this repository. It is binding for both
human contributors and AI agents: **unit tests are mandatory for newly written code**, new tests
must follow the conventions below, and existing tests are the reference implementation — when in
doubt, look at a neighboring test file in `PlexToJellyfinSync.Tests` before inventing a new
pattern.

## Unit tests vs. other test types

1. **Unit tests**

   A unit test exercises an individual component or method in isolation — `WatchAggregator`,
   `PathMapper`, `NfoWriter`, `MediaItemWriter`, `SeriesAggregateWriter`, `LibraryReconciler`, `StateStore`, `SyncStatusService`, the login/throttle security
   classes. This is the large majority of `PlexToJellyfinSync.Tests`.

2. **Integration-style tests**

   A few tests exercise a real collaborator instead of a fake to verify wiring:
   `ServiceCollectionExtensionsTests` builds a real `ServiceProvider` from
   `AddPlexToJellyfinSync` and resolves services/options/the named Plex `HttpClient` (via
   `IHttpClientFactory`) from it; `PlexClient` is tested against a real `HttpClient` wired to
   `StubHttpMessageHandler` so the actual JSON deserialization and URL construction is exercised
   end to end; `SyncOrchestratorTests` drives the real `SyncOrchestrator` with its real collaborators
   (`MediaItemWriter`, `SeriesAggregateWriter`, `LibraryReconciler`) over fakes for the outer
   dependencies (`FakePlexClient`, `FakeStateStore`, `RecordingNfoWriter`, `StubPathMapper`) to
   verify the orchestration logic itself, not just each collaborator in isolation.

3. **Load tests**

   PlexToJellyfinSync does not currently have load tests — the sync workload (one Plex server,
   one user, polling once a minute) does not warrant one.

## Why unit test?

- **Fast feedback.** The suite runs in seconds without a running Plex server, Jellyfin instance,
  or filesystem fixtures beyond a temp directory and the JSON samples under `TestData/`.
- **Protection against regression.** The NFO writer's core promise — existing files are only ever
  touched in their watch fields — and the path mapper's traversal defenses are exactly the kind of
  behavior that silently breaks under refactoring without tests pinning it down.
- **Executable documentation.** A well-named test tells the reader what a component does for a
  given scenario without needing to read its implementation.
- **Less coupled code.** Every production class in this codebase is used through an interface
  from `PlexToJellyfinSync.Core.Abstractions`; that boundary is what makes hand-written fakes
  possible, and it exists largely because the code was written to be testable this way.

## Test stack

| Concern | Tooling |
| --- | --- |
| Test framework | MSTest 4.x (`[TestClass]`, `[TestMethod]`, `[DataRow]`) |
| Assertions | MSTest `Assert` / `CollectionAssert` APIs only — no FluentAssertions |
| Mocking | None. The project has no mocking framework; exercise real objects or hand-written fakes/stubs (see [Test doubles](#test-doubles) below) instead of introducing NSubstitute or Moq |
| DI container | Real `Microsoft.Extensions.DependencyInjection` `ServiceCollection`/`ServiceProvider`, built via the production `AddPlexToJellyfinSync` extension |
| HTTP | Real `HttpClient` wired to a fake `HttpMessageHandler` (`StubHttpMessageHandler`), never a mocked `HttpClient` |
| Time | `TimeProvider` injected everywhere it matters (e.g. `LoginThrottle`), faked in tests with `TestTimeProvider` instead of `Thread.Sleep`/`DateTimeOffset.UtcNow` |
| Code coverage | `coverlet.collector`, collected via `dotnet test --collect:"XPlat Code Coverage"` |

Do not introduce xUnit, NUnit, FluentAssertions, or a mocking library — the project standardizes
on MSTest and MSTest's own `Assert`/`CollectionAssert` APIs, exercising real collaborators or
hand-written test doubles wherever possible.

## Where tests live

- All tests live in the single `PlexToJellyfinSync.Tests` project (`tests/PlexToJellyfinSync.Tests`),
  referenced from `PlexToJellyfinSync.slnx`, with project references to all four production
  projects (`Core`, `Data`, `Service`, and the `PlexToJellyfinSync` host — the last one via
  `FrameworkReference Include="Microsoft.AspNetCore.App"` so host-project types are testable too).
- The project has no subfolder structure — every test class and test double lives directly under
  `tests/PlexToJellyfinSync.Tests/`, one file per type, named `{TypeUnderTest}Tests.cs` (for
  example `NfoWriterTests.cs`, `PathMapperTests.cs`, `SyncOrchestratorTests.cs`). Keep following
  this flat layout instead of introducing per-feature subfolders unless the project structure
  itself changes.
- `MSTestSettings.cs` carries `[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]` —
  tests run in parallel per method by default. Do not rely on shared mutable static state between
  tests, and do not assume test execution order.
- `tests/PlexToJellyfinSync.Tests/PlexToJellyfinSync.Tests.csproj` has
  `<Using Include="Microsoft.VisualStudio.TestTools.UnitTesting" />` as a global using, so `using
  Microsoft.VisualStudio.TestTools.UnitTesting;` is never needed in a test file.

## Test doubles

There is no mocking framework in this project. Instead, `PlexToJellyfinSync.Tests` has a small set
of hand-written fakes and stubs, each implementing the interface or base type it stands in for
directly; they are listed below.

When a new component needs a test double for one of its collaborators, follow this pattern: a
plain `internal sealed class` implementing the interface, with public settable properties for
input data and public gettable properties/lists for anything the test needs to assert was
called. Do not reach for a mocking library instead.

The doubles, one line each: the double, where it lives and what it stands in for; how it behaves is read in its code:

- `FakePlexClient` (`FakePlexClient.cs`) — `IPlexClient`
- `FakeStateStore` (`FakeStateStore.cs`) — `IStateStore`
- `StubPathMapper` (`StubPathMapper.cs`) — `IPathMapper`
- `RecordingNfoWriter` (`RecordingNfoWriter.cs`, records `NfoWriteRecord`) — `INfoWriter`
- `FakeSyncOrchestrator` (`FakeSyncOrchestrator.cs`) — `ISyncOrchestrator` for the `Worker`
- `FakeSyncStatusProvider` (`FakeSyncStatusProvider.cs`) — `ISyncStatusProvider` for the dashboard
- `StubDashboardLoginService` (`StubDashboardLoginService.cs`) — `IDashboardLoginService` for the login endpoints
- `StubHttpMessageHandler` (`StubHttpMessageHandler.cs`) — Plex's HTTP answers behind the real `HttpClient`
- `FakeHttpClientFactory` (`FakeHttpClientFactory.cs`) — `IHttpClientFactory`
- `StubAntiforgery` (`StubAntiforgery.cs`) — ASP.NET Core's `IAntiforgery`
- `TestTimeProvider` (`TestTimeProvider.cs`) — the clock (`TimeProvider`)
- `RecordingWorkerLogger` (`RecordingWorkerLogger.cs`) — `ILogger<Worker>`
- `RecordingSyncStatusLogger` (`RecordingSyncStatusLogger.cs`) — `ILogger<SyncStatusService>`
- `RecordingStateStoreLogger` (`RecordingStateStoreLogger.cs`) — `ILogger<StateStore>`
- `RecordingNfoWriterLogger` (`RecordingNfoWriterLogger.cs`) — `ILogger<NfoWriter>`
- `RecordingPlexClientLogger` (`RecordingPlexClientLogger.cs`) — `ILogger<PlexClient>`
- `RecordingForwardedHeadersWarningLogger` (`RecordingForwardedHeadersWarningLogger.cs`) —
  `ILogger<ForwardedHeadersWarning>`

## Naming your tests

Test method names are a single PascalCase identifier with no underscores, built from three parts,
concatenated directly — this is a binding project rule enforced by the `RH4103` analyzer, which
rejects underscores in member names:

- The name of the **type or method** being tested.
- The **scenario** under which it's being tested.
- The **expected behavior** when the scenario is invoked.

**Examples from this codebase:**

```csharp
public void WatchAggregatorAllWatchedReturnsWatched()
public void WatchAggregatorPartiallyWatchedReturnsNotWatched()
public void WatchAggregatorNoChildrenReturnsDefault()
public void ServiceCollectionExtensionsBindsConfigurationSections()
public void ServiceCollectionExtensionsRegistersSharedStateAsSingleton()
```

Test class names follow `{TypeUnderTest}Tests` (for example `WatchAggregatorTests`,
`ServiceCollectionExtensionsTests`, `PlexClientTests`), `[TestClass]`, `public sealed class`. A type whose tests grow
large is split by concern into `{TypeUnderTest}{Concern}Tests` (for example `PlexClientFailureTests`), one file each.

## Criterion ids

A test written for an acceptance criterion of a squad plan or spec carries the criterion's id as a test category,
`[TestCategory("AC3")]` on the test method, so that `.squad/tools/plan-check.py --matrix` finds it by id after a
rename or a split; a test that asserts several criteria carries each id. The method name follows
[Naming your tests](#naming-your-tests) unchanged.

## Arranging your tests

Follow Arrange, Act, Assert without labeling the sections with comments — a blank line before the
act and before the assert block is enough to separate them, consistent with the blank-line rules
in [`AGENTS.md`](../AGENTS.md).

```csharp
[TestMethod]
public void WatchAggregatorAllWatchedReturnsWatched()
{
    var children = new List<WatchInfo>
                   {
                       new() { Watched = true, PlayCount = 1, LastPlayed = DateTimeOffset.UnixEpoch.AddDays(1) },
                       new() { Watched = true, PlayCount = 2, LastPlayed = DateTimeOffset.UnixEpoch.AddDays(2) }
                   };

    var result = WatchAggregator.Aggregate(children);

    Assert.IsTrue(result.Watched, "Aggregate should be watched!");
    Assert.AreEqual(DateTimeOffset.UnixEpoch.AddDays(2), result.LastPlayed, "Last played should be the maximum!");
}
```

## Always include an assertion message

Every `Assert.*` call must include a message explaining what the assertion guarantees — not what
it checks mechanically, but why it matters, exactly as every existing test in this project already
does:

```csharp
Assert.IsNotNull(carStatus, "The registration should resolve the state store!");
```

Prefer the specific MSTest `Assert`/`CollectionAssert` member over `Assert.IsTrue` /
`Assert.IsFalse` wrapping a boolean expression — e.g. `Assert.HasCount(1, collection, message)`
instead of `Assert.IsTrue(collection.Count == 1, message)`, or `Assert.AreSame(a, b, message)`
instead of `Assert.IsTrue(ReferenceEquals(a, b), message)` — SonarQube flags the latter. The same goes
for `StringAssert`: use `Assert.Contains` / `Assert.StartsWith` (MSTEST0046).

Pass `TestContext.CancellationToken` to every call in a test that accepts a cancellation token —
`Task.Run`, `Task.Delay`, any `*Async` API (MSTEST0049 / S8949). Inject the context through the
constructor, like the constructor of `NfoWriterTests` (the file's older async calls predate this rule
and are not a model):

```csharp
private readonly TestContext _testContext;

public NfoWriterTests(TestContext testContext)
{
    _testContext = testContext;
}
```

The MSTest analyzer rules are info-level: they never show up as build warnings, but SonarQube Cloud
reports them. `python3 .squad/tools/analyzer-check.py` lists them for changed files before a push.

## Write minimally passing tests

Use the simplest input that exercises the behavior under test — a two-element `WatchInfo` list
for an aggregation rule, a single JSON fixture for a deserialization edge case, a minimal
`MediaItem` for an NFO field — rather than routing through the full sync pipeline when a narrower
test proves the same thing. Minimal tests stay resilient to unrelated changes elsewhere and keep
the focus on behavior rather than implementation details.

## Avoid logic in tests

Do not add `if`, `for`, `while`, or `switch` statements inside a test body. When multiple inputs
must be checked against the same behavior, use MSTest's `[DataRow]` on a single parameterized
`[TestMethod]` instead of writing conditional logic.

## Prefer helper methods over constructor setup

MSTest constructs a fresh test class instance per test, so shared state is already isolated. Even
so, factor repeated setup into a private (or private static) helper method rather than a
constructor, following the `#region Methods` ordering from [`AGENTS.md`](../AGENTS.md) — see
`ServiceCollectionExtensionsTests.BuildProvider(values)` for the pattern used throughout this
project: a private static helper that builds a real `ServiceProvider` from an in-memory
configuration dictionary, called from every test in the class instead of duplicating the setup.

**Why?** All setup relevant to a test stays visible from the call site, and there is no risk of
over-setting-up state that later tests then depend on — which matters even more here because
tests run in parallel per method (`MSTestSettings.cs`).

## Avoid multiple acts

Include a single logical action per test. When a scenario needs multiple related outcomes
checked, that's still one act followed by multiple assertions — not multiple acts. Add a separate
`[TestMethod]`, or a `[DataRow]`-parameterized test, for each distinct scenario instead of
branching within one test.

## Testing against the filesystem and the clock

- `NfoWriterTests` and `StateStoreTests` write to a real temporary directory (create one per test
  or per test class and clean it up) rather than mocking the filesystem — `NfoWriter` and
  `StateStore` are thin enough wrappers around `System.IO`/`System.Xml.Linq` that a real
  round-trip is both simple and the most faithful test of what Jellyfin will actually read.
- Never call `Thread.Sleep` or rely on wall-clock time to test timing-sensitive logic (lockout
  windows, backoff delays, session expiry). Inject `TimeProvider` into the component under test
  and drive it with `TestTimeProvider`, following `LoginThrottleTests`.
- **Time bounds as a ratio.** A time bound that cannot be tested as a count (allocations, iterations) — a
  quadratic check that must stay linear, say — is an exception to the real clock: measure two durations
  in the same test (the base input and a multiple of it) and assert their **ratio**, never an absolute
  duration; set the limit to at least three times the highest ratio measured, with the coverage
  instrumentation of *Test with coverage* (`.squad/stack.md`) included.
- **Hang guard.** A test whose regression would block a thread for good (the open of a FIFO) runs the call in
  `Task.Run`, bounds the wait with `WaitAsync` and a generous real-time limit, releases what blocks (opens the
  FIFO's other end: for writing when the call reads, for reading when it writes) and fails on the timeout; the limit
  only keeps the run from hanging and is never the assertion of a duration. The shared helper is
  `UnixSpecialFile`: `CreateFifo` places the FIFO, `WaitWithHangGuardAsync` waits for the started call.

## Testing the DI registration

When a new service is added to `ServiceCollectionExtensions.AddPlexToJellyfinSync`, add coverage
in `ServiceCollectionExtensionsTests` following the existing groups: that it resolves
(`ServiceCollectionExtensionsRegistersSyncPipeline`-style), that its lifetime is correct if it
holds shared state (`ServiceCollectionExtensionsRegistersSharedStateAsSingleton`-style), and that
any new configuration section is bound (`ServiceCollectionExtensionsBindsConfigurationSections`-
style) using `new ConfigurationBuilder().AddInMemoryCollection(values).Build()` — never a real
`appsettings.json` file — as the configuration source.

## XML documentation on tests

Per [`AGENTS.md`](../AGENTS.md), XML documentation is required on all members, including test classes and test methods. Document
what the test verifies, not what MSTest attribute it carries:

```csharp
/// <summary>
/// When all children are watched the aggregate is watched
/// </summary>
[TestMethod]
public void WatchAggregatorAllWatchedReturnsWatched()
{
    // ...
}
```

## Tests that read repository documents

`.gitattributes` may check files out with CRLF (`*.md text eol=crlf`), so on a CI runner a document carries
`\r\n` where the repository blob has `\n`. A test or script that reads a repository document (`*.md`, and the
other files `.gitattributes` checks out with CRLF) normalizes `\r\n` to `\n` before it compares lines or feeds
them to a shell. The first such test also tests the normalizer with CRLF input.

## Code coverage

Code coverage is collected with `coverlet.collector`, already referenced by
`PlexToJellyfinSync.Tests` — no separate installation is needed to collect coverage during
`dotnet test`.

Run the full suite with coverage collection:

```shell
dotnet test PlexToJellyfinSync.slnx -c Release --no-build --logger trx --collect:"XPlat Code Coverage"
```

This writes a `coverage.cobertura.xml` report. CI runs the same command with
`-- DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Format=opencover`, so it produces
the `coverage.opencover.xml` it feeds into SonarQube Cloud (see `.github/workflows/ci.yml`). For the local
coverage gate, use the commands below.

**Threshold: at least 80 % coverage on new or changed production code, and at least 80 % line coverage
overall** — the same measure as SonarQube's "coverage on new code": covered lines and branch conditions together,
so an untested arm of a `switch` or an `if` counts on a changed line. Both values are set in
`.squad/tools/squad_settings.py` (`COVERAGE_THRESHOLD`, `COVERAGE_OVERALL_THRESHOLD`); the overall one may
start lower in a repository adopted with a coverage debt and is only ever raised. Check it locally before a
push:

```shell
rm -rf TestResults
dotnet test PlexToJellyfinSync.slnx -c Release --no-build --collect:"XPlat Code Coverage" --results-directory ./TestResults
python3 .squad/tools/coverage-check.py
```

The script lists every changed file under `src/` with its covered/coverable changed lines, the branch
conditions on them and the uncovered lines and conditions, and exits non-zero below the threshold (a diff with neither production nor test code only reports overall coverage). Lines that genuinely cannot be covered by
a unit test (for example host startup glue) need an explicit, recorded decision — they are not silently
accepted.

## Checklist for new tests

- [ ] New production code has accompanying unit tests — this is mandatory, not optional.
- [ ] `python3 .squad/tools/analyzer-check.py` reports no diagnostic in a changed test file (MSTest
      analyzer rules are info-level and only visible there or in SonarQube Cloud).
- [ ] At least 80 % coverage (lines and branch conditions) on new/changed production code and 80 % line
      coverage overall (`.squad/tools/coverage-check.py`).
- [ ] Test class named `{TypeUnderTest}Tests`, placed directly in
      `tests/PlexToJellyfinSync.Tests/` (no subfolders).
- [ ] Test method named `{TypeUnderTest}{Scenario}{ExpectedResult}` (PascalCase, no underscores); a test for a
      squad acceptance criterion carries its id as `[TestCategory("AC3")]`.
- [ ] `[TestClass]` / `[TestMethod]` (MSTest), `[DataRow]` instead of in-test branching for
      multiple inputs.
- [ ] Arrange / Act / Assert, separated by blank lines, one act per test.
- [ ] Every `Assert.*` call includes an explanatory message.
- [ ] No mocking library introduced — real objects, real `ServiceProvider`/`HttpClient`, or a
      hand-written fake/stub implementing the relevant `Core.Abstractions` interface instead.
- [ ] Timing-sensitive logic driven through an injected `TimeProvider`, not `Thread.Sleep` or the
      real clock (a time bound: the ratio of two durations, see above).
- [ ] Shared setup factored into a private/static helper method, not a constructor.
- [ ] `#region` layout and XML docs follow [`AGENTS.md`](../AGENTS.md).
- [ ] *Format* from `.squad/stack.md` run before committing.
