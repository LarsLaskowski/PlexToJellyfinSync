using System.Net;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using PlexToJellyfinSync.Core.Enums;
using PlexToJellyfinSync.Core.Models;
using PlexToJellyfinSync.Core.Options;
using PlexToJellyfinSync.Service;

namespace PlexToJellyfinSync.Tests;

/// <summary>
/// Tests for <see cref="PlexClient"/>
/// </summary>
[TestClass]
public sealed class PlexClientTests
{
    #region Constants

    private const string NoUsableAccountWarning = "Could not auto-detect the Plex owner account id: the account list contains no account with a positive id, defaulting to 1 (set Plex:OwnerAccountId to choose the owner)";

    private const string AccountsJson = """
                                        {
                                          "MediaContainer": {
                                            "Account": [
                                              { "id": 0, "name": "" },
                                              { "id": 9, "name": "guest" },
                                              { "id": 4, "name": "owner" }
                                            ]
                                          }
                                        }
                                        """;

    private const string LibrariesJson = """
                                         {
                                           "MediaContainer": {
                                             "Directory": [
                                               { "key": "1", "title": "Movies", "type": "movie" },
                                               { "key": "2", "title": "Shows", "type": "show" },
                                               { "key": "3", "title": "Music", "type": "artist" },
                                               { "title": "Broken" }
                                             ]
                                           }
                                         }
                                         """;

    private const string HistoryJson = """
                                       {
                                         "MediaContainer": {
                                           "Metadata": [
                                             { "ratingKey": "10", "viewedAt": 1767225600, "accountID": 4 },
                                             { "ratingKey": "11", "viewedAt": 1767139200, "accountID": 4 },
                                             { "ratingKey": "12", "viewedAt": 1767225600, "accountID": 8 },
                                             { "ratingKey": "13", "viewedAt": 1767312000 },
                                             { "ratingKey": "14", "accountID": 4 },
                                             { "viewedAt": 1767312000, "accountID": 4 }
                                           ]
                                         }
                                       }
                                       """;

    private const string MovieJson = """
                                     {
                                       "MediaContainer": {
                                         "Metadata": [
                                           {
                                             "ratingKey": "12345",
                                             "type": "movie",
                                             "title": "Heat",
                                             "titleSort": "Heat",
                                             "originalTitle": "Heat",
                                             "year": 1995,
                                             "summary": "A crew of thieves",
                                             "studio": "Warner Bros.",
                                             "duration": 10260000,
                                             "originallyAvailableAt": "1995-12-15",
                                             "addedAt": 1600000000,
                                             "Genre": [ { "tag": "Crime" }, { "tag": "Drama" }, { } ],
                                             "Guid": [ { "id": "imdb://tt0113277?lang=en" }, { "id": "tmdb://949" }, { "id": "broken" } ],
                                             "Media": [ { "Part": [ { "file": "/data/Movies/Heat (1995)/Heat.mkv" } ] } ],
                                             "viewCount": 2,
                                             "lastViewedAt": 1700000000
                                           }
                                         ]
                                       }
                                     }
                                     """;

    private const string EpisodesJson = """
                                        {
                                          "MediaContainer": {
                                            "Metadata": [
                                              {
                                                "ratingKey": "501",
                                                "type": "episode",
                                                "title": "Pilot",
                                                "index": 1,
                                                "parentIndex": 2,
                                                "grandparentTitle": "Breaking Bad",
                                                "grandparentRatingKey": "500",
                                                "Media": [ { "Part": [ { "file": "/data/Shows/Breaking Bad/Season 02/S02E01.mkv" } ] } ]
                                              }
                                            ]
                                          }
                                        }
                                        """;

    private const string EmptyContainerJson = """
                                              {
                                                "MediaContainer": { }
                                              }
                                              """;

    private const string InvalidFilePathJson = """
                                               {
                                                 "MediaContainer": {
                                                   "Metadata": [
                                                     {
                                                       "ratingKey": "12345",
                                                       "type": "movie",
                                                       "title": "Heat",
                                                       "Media": [ { "Part": [ { "file": "/data/Movies/Heat\u0000.mkv" } ] } ]
                                                     }
                                                   ]
                                                 }
                                               }
                                               """;

    private const string InvalidRatingKeyJson = """
                                                {
                                                  "MediaContainer": {
                                                    "Metadata": [
                                                      {
                                                        "ratingKey": "12\n345",
                                                        "type": "movie",
                                                        "title": "Heat"
                                                      }
                                                    ]
                                                  }
                                                }
                                                """;

    #endregion // Constants

    #region Fields

    private readonly TestContext _testContext;

    #endregion // Fields

    #region Constructors

    /// <summary>
    /// Constructor
    /// </summary>
    /// <param name="testContext">Test context</param>
    public PlexClientTests(TestContext testContext)
    {
        _testContext = testContext;
    }

    #endregion // Constructors

    #region Methods

    /// <summary>
    /// Each outgoing request asks the injected <see cref="IHttpClientFactory"/> for a client, instead of
    /// a single client instance being captured for the lifetime of this (singleton) client
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientEachRequestAsksHttpClientFactoryForAClient()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/accounts"] = AccountsJson;
        handler.Responses["/library/sections"] = LibrariesJson;

        using var httpClient = CreateHttpClient(handler);
        var factory = new FakeHttpClientFactory(httpClient);
        var client = new PlexClient(factory, NullLogger<PlexClient>.Instance, Options.Create(new PlexOptions()));

        await client.GetOwnerAccountIdAsync(CancellationToken.None);
        await client.GetLibrariesAsync(CancellationToken.None);

        Assert.AreEqual(2, factory.CreateClientCallCount, "Each of the two requests should ask the factory for a client!");
    }

    /// <summary>
    /// A configured owner account id is used without contacting Plex
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientConfiguredOwnerAccountIdSkipsRequest()
    {
        using var handler = new StubHttpMessageHandler();
        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient,
                                  new PlexOptions
                                  {
                                      OwnerAccountId = 42
                                  });

        var ownerId = await client.GetOwnerAccountIdAsync(CancellationToken.None);

        Assert.AreEqual(42, ownerId, "The configured owner account id should be used!");
        Assert.IsEmpty(handler.Requests, "A configured owner account id should not trigger a request!");
    }

    /// <summary>
    /// Without configuration the lowest positive account id is detected as owner
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientDetectsLowestPositiveAccountIdAsOwner()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/accounts"] = AccountsJson;

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var ownerId = await client.GetOwnerAccountIdAsync(CancellationToken.None);

        Assert.AreEqual(4, ownerId, "The lowest positive account id should be detected as owner!");
        Assert.IsEmpty(logger.Warnings, "A detected owner account should not log a warning!");
    }

    /// <summary>
    /// An account answer without an account of positive id falls back to the default owner account id
    /// and logs one warning without an exception
    /// </summary>
    /// <param name="body">Body of the account answer</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DataRow("null", DisplayName = "null body")]
    [DataRow("{}", DisplayName = "no MediaContainer")]
    [DataRow("""{"MediaContainer":{}}""", DisplayName = "no Account")]
    [DataRow("""{"MediaContainer":{"Account":[]}}""", DisplayName = "empty Account list")]
    [DataRow("""{"MediaContainer":{"Account":[{"id":0,"name":""},{"id":-3,"name":"x"}]}}""", DisplayName = "only non-positive ids")]
    [DataRow("""{"MediaContainer":{"Account":[null]}}""", DisplayName = "null Account element")]
    public async Task PlexClientGetOwnerAccountIdWithoutUsableAccountLogsWarningAndFallsBackToDefaultOwner(string body)
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/accounts"] = body;

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var ownerId = await client.GetOwnerAccountIdAsync(CancellationToken.None);

        Assert.AreEqual(1, ownerId, "An answer without a usable account should fall back to account id 1!");
        Assert.HasCount(1, logger.Warnings, "An answer without a usable account should log exactly one warning!");
        Assert.AreEqual(NoUsableAccountWarning, logger.Warnings[0].Message, "The warning should carry the no-usable-account text!");
        Assert.IsNull(logger.Warnings[0].Exception, "The warning should not carry an exception!");
    }

    /// <summary>
    /// A <c>null</c> account element is skipped and the remaining account is detected as owner without a warning
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetOwnerAccountIdWithNullAccountElementDetectsRemainingOwner()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/accounts"] = """{"MediaContainer":{"Account":[null,{"id":7}]}}""";

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var ownerId = await client.GetOwnerAccountIdAsync(CancellationToken.None);

        Assert.AreEqual(7, ownerId, "The account after the null element should be detected as owner!");
        Assert.IsEmpty(logger.Warnings, "A detected owner account should not log a warning!");
    }

    /// <summary>
    /// A failing account request falls back to the default owner account id
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientFailingAccountRequestFallsBackToDefaultOwner()
    {
        using var handler = new StubHttpMessageHandler();
        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var ownerId = await client.GetOwnerAccountIdAsync(CancellationToken.None);

        Assert.AreEqual(1, ownerId, "A failing account request should fall back to account id 1!");
        Assert.HasCount(1, logger.Warnings, "A failing account request should log exactly one warning!");
        Assert.IsInstanceOfType<HttpRequestException>(logger.Warnings[0].Exception, "The warning should carry the request failure!");
        Assert.AreNotEqual(NoUsableAccountWarning, logger.Warnings[0].Message, "A failing request should not log the no-usable-account text!");
    }

    /// <summary>
    /// A canceled request to auto-detect the owner account id propagates the cancellation instead of
    /// being swallowed and defaulting to account id 1
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetOwnerAccountIdWithCanceledTokenPropagatesCancellation()
    {
        using var handler = new StubHttpMessageHandler();
        using var httpClient = CreateHttpClient(handler);
        using var cancellation = new CancellationTokenSource();

        var client = CreateClient(httpClient);

        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(async () => await client.GetOwnerAccountIdAsync(cancellation.Token),
                                                             "A canceled auto-detect request should propagate the cancellation!");
    }

    /// <summary>
    /// An unauthorized or forbidden response to the auto-detect request propagates instead of being
    /// swallowed and masked as a benign "could not auto-detect" fallback to account id 1
    /// </summary>
    /// <param name="statusCode">Status code Plex answers the auto-detect request with</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DataRow(HttpStatusCode.Unauthorized, DisplayName = "401 Unauthorized")]
    [DataRow(HttpStatusCode.Forbidden, DisplayName = "403 Forbidden")]
    public async Task PlexClientGetOwnerAccountIdWithAuthFailureResponsePropagatesException(HttpStatusCode statusCode)
    {
        using var handler = new StubHttpMessageHandler();

        handler.StatusCodes["/accounts"] = statusCode;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        await Assert.ThrowsAsync<HttpRequestException>(async () => await client.GetOwnerAccountIdAsync(CancellationToken.None),
                                                       "An auth failure on the auto-detect response should be surfaced instead of defaulting to account id 1!");
    }

    /// <summary>
    /// A malformed JSON response to the auto-detect request still falls back to the default owner
    /// account id
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetOwnerAccountIdWithMalformedResponseFallsBackToDefaultOwner()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/accounts"] = "{ not valid json";

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var ownerId = await client.GetOwnerAccountIdAsync(CancellationToken.None);

        Assert.AreEqual(1, ownerId, "A malformed auto-detect response should fall back to account id 1!");
        Assert.HasCount(1, logger.Warnings, "A malformed response should log exactly one warning!");
        Assert.IsInstanceOfType<JsonException>(logger.Warnings[0].Exception, "The warning should carry the parse failure!");
        Assert.AreNotEqual(NoUsableAccountWarning, logger.Warnings[0].Message, "A malformed response should not log the no-usable-account text!");
    }

    /// <summary>
    /// A request timeout unrelated to the caller's own cancellation token still propagates instead of
    /// being swallowed and defaulting to account id 1, since the caller distinguishes it from a genuine
    /// cancellation and records it as a normal, retried sync failure
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetOwnerAccountIdWithTimeoutPropagatesException()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Exceptions["/accounts"] = () => new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout");

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        await Assert.ThrowsAsync<OperationCanceledException>(async () => await client.GetOwnerAccountIdAsync(CancellationToken.None),
                                                             "A timeout unrelated to the caller's own token should propagate instead of defaulting to account id 1!");
    }

    /// <summary>
    /// Library sections are mapped to their media kind and entries without key are dropped
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibrariesMapsKinds()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/sections"] = LibrariesJson;

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var libraries = await client.GetLibrariesAsync(CancellationToken.None);

        Assert.IsEmpty(logger.Warnings, "A section without a key should be dropped silently!");
        Assert.HasCount(3, libraries, "Only sections carrying a key should be reported!");
        Assert.AreEqual(MediaKind.Movie, libraries[0].Kind, "A movie section should be mapped to the movie kind!");
        Assert.AreEqual("Movies", libraries[0].Title, "The section title should be mapped!");
        Assert.AreEqual(MediaKind.Series, libraries[1].Kind, "A show section should be mapped to the series kind!");
        Assert.AreEqual(MediaKind.Unknown, libraries[2].Kind, "An unsupported section type should be mapped to the unknown kind!");
    }

    /// <summary>
    /// <c>null</c> elements of the library list are skipped
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibrariesSkipsNullDirectoryElements()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/sections"] = """{"MediaContainer":{"Directory":[null,{"key":"1","title":"Movies","type":"movie"},null]}}""";

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var libraries = await client.GetLibrariesAsync(CancellationToken.None);

        Assert.HasCount(1, libraries, "Only the library element that is not null should be reported!");
        Assert.AreEqual("1", libraries[0].Key, "The library behind the null elements should be mapped!");
    }

    /// <summary>
    /// A missing library container is reported as an empty list
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibrariesWithoutDirectoryReturnsEmpty()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/sections"] = EmptyContainerJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var libraries = await client.GetLibrariesAsync(CancellationToken.None);

        Assert.IsEmpty(libraries, "An empty container should be reported as an empty list!");
    }

    /// <summary>
    /// History entries are filtered by timestamp and account and ordered ascending
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceFiltersAndOrdersEntries()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/status/sessions/history/all"] = HistoryJson;

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);
        var since = DateTimeOffset.FromUnixTimeSeconds(1767139200);

        var entries = await client.GetHistorySinceAsync(since, 4, CancellationToken.None);

        Assert.IsEmpty(logger.Warnings, "An entry without a rating key should be ignored silently!");
        Assert.HasCount(2, entries, "Only newer entries of the requested account should be reported!");
        Assert.AreEqual("10", entries[0].RatingKey, "Entries should be ordered ascending by viewed-at!");
        Assert.AreEqual("13", entries[1].RatingKey, "An entry without account id should be attributed to the requested account!");
        Assert.AreEqual(4, entries[1].AccountId, "A missing account id should default to the requested account!");
    }

    /// <summary>
    /// The history request carries the account id and a bounded container size
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceSendsAccountAndPageSize()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/status/sessions/history/all"] = HistoryJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        await client.GetHistorySinceAsync(DateTimeOffset.UnixEpoch, 4, CancellationToken.None);

        Assert.HasCount(1, handler.Requests, "Exactly one request should have been sent!");
        Assert.IsTrue(handler.Requests[0].Contains("accountID=4", StringComparison.Ordinal), "The request should carry the account id!");
        Assert.IsTrue(handler.Requests[0].Contains("X-Plex-Container-Size=500", StringComparison.Ordinal), "The request should bound the page size!");
    }

    /// <summary>
    /// A full page that already reaches "since" stops pagination instead of fetching further pages
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceStopsPagingOnceSinceIsReached()
    {
        using var handler = new StubHttpMessageHandler();

        var since = DateTimeOffset.FromUnixTimeSeconds(1_600_000_250);

        // A full 500-entry page, sorted descending: the first 250 entries are newer than "since",
        // the remaining 250 are at or before it, so pagination should stop after this one page.
        var pageEntries = Enumerable.Range(0, 500)
                                    .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "viewedAt": {{1_600_000_500 - i}}, "accountID": 4 }""");
        var pageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", pageEntries)}} ] } }""";

        // Served only once: an unexpected second request should fail loudly instead of the
        // handler serving the same full page forever and hanging the test.
        handler.ResponseSequences["/status/sessions/history/all"] = new Queue<string>([pageJson]);

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var entries = await client.GetHistorySinceAsync(since, 4, CancellationToken.None);

        Assert.HasCount(1, handler.Requests, "A full page that reaches \"since\" should not trigger a further request!");
        Assert.HasCount(250, entries, "Only entries newer than \"since\" should be reported!");
        Assert.AreEqual("1249", entries[0].RatingKey, "The oldest reported entry should be the one just newer than \"since\"!");
        Assert.AreEqual("1000", entries[^1].RatingKey, "The newest entry should be last once ordered ascending!");
    }

    /// <summary>
    /// A full first page of history is followed by a second page instead of being silently truncated
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySincePagesBeyondFirstFullPage()
    {
        using var handler = new StubHttpMessageHandler();

        var since = DateTimeOffset.FromUnixTimeSeconds(1_600_000_000);

        // Page 1: 500 entries, all newer than "since", sorted descending, none reaching "since" yet.
        var firstPageEntries = Enumerable.Range(0, 500)
                                         .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "viewedAt": {{1_700_000_000 - i}}, "accountID": 4 }""");
        var firstPageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", firstPageEntries)}} ] } }""";

        // Page 2: a single entry older than "since", ending the pagination.
        const string secondPageJson = """
                                      {
                                        "MediaContainer": {
                                          "Metadata": [
                                            { "ratingKey": "2000", "viewedAt": 1500000000, "accountID": 4 }
                                          ]
                                        }
                                      }
                                      """;

        handler.ResponseSequences["/status/sessions/history/all"] = new Queue<string>([firstPageJson, secondPageJson]);

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var entries = await client.GetHistorySinceAsync(since, 4, CancellationToken.None);

        Assert.HasCount(2, handler.Requests, "A full first page should trigger a second, paged request!");
        Assert.Contains("X-Plex-Container-Start=0", handler.Requests[0], "The first request should start at offset zero!");
        Assert.Contains("X-Plex-Container-Start=500", handler.Requests[1], "The second request should start after the first page!");
        Assert.HasCount(500, entries, "All entries from the first page should be reported, not silently truncated!");
        Assert.AreEqual("1499", entries[0].RatingKey, "The oldest entry from the first page should be first once ordered ascending!");
        Assert.AreEqual("1000", entries[^1].RatingKey, "The newest entry from the first page should be last once ordered ascending!");
    }

    /// <summary>
    /// A server that ignores the paging parameters and keeps returning the same full history page
    /// does not loop forever
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceStopsOnNonAdvancingPage()
    {
        using var handler = new StubHttpMessageHandler();

        // A full 500-entry page, all newer than "since", so nothing here reaches "since" and a
        // well-behaved server would be asked for a further page.
        var pageEntries = Enumerable.Range(0, 500)
                                    .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "viewedAt": {{1_700_000_000 - i}}, "accountID": 4 }""");
        var pageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", pageEntries)}} ] } }""";

        // Registered as a plain response rather than a sequence: every request to this path, no
        // matter its "X-Plex-Container-Start", is answered with the exact same full first page.
        handler.Responses["/status/sessions/history/all"] = pageJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var entries = await client.GetHistorySinceAsync(DateTimeOffset.UnixEpoch, 4, CancellationToken.None);

        Assert.HasCount(2, handler.Requests, "A non-advancing repeat of the first page should stop pagination after one retry!");
        Assert.HasCount(500, entries, "Only the entries from the first page should be reported, not duplicated!");
    }

    /// <summary>
    /// A rewatch of the item that leads a page does not falsely trigger the non-advancing-page guard
    /// on the genuinely next page
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceRewatchAtPageBoundaryKeepsPaging()
    {
        using var handler = new StubHttpMessageHandler();

        // Page 1: a full 500-entry page, leading with rating key "1000" watched at 1_700_000_000.
        var firstPageEntries = Enumerable.Range(0, 500)
                                         .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "viewedAt": {{1_700_000_000 - i}}, "accountID": 4 }""");
        var firstPageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", firstPageEntries)}} ] } }""";

        // Page 2: leads with an earlier, separate viewing of the same item ("1000" rewatched), plus
        // two further entries. The rating key repeats but the viewed-at timestamp does not, so this
        // is a genuinely different page and must not be mistaken for a non-advancing repeat.
        const string secondPageJson = """
                                      {
                                        "MediaContainer": {
                                          "Metadata": [
                                            { "ratingKey": "1000", "viewedAt": 900000000, "accountID": 4 },
                                            { "ratingKey": "2000", "viewedAt": 899999999, "accountID": 4 },
                                            { "ratingKey": "2001", "viewedAt": 899999998, "accountID": 4 }
                                          ]
                                        }
                                      }
                                      """;

        handler.ResponseSequences["/status/sessions/history/all"] = new Queue<string>([firstPageJson, secondPageJson]);

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var entries = await client.GetHistorySinceAsync(DateTimeOffset.UnixEpoch, 4, CancellationToken.None);

        Assert.HasCount(2, handler.Requests, "A rewatch leading the next page should not stop pagination early!");
        Assert.HasCount(503, entries, "Entries from both pages should be reported, including the rewatch!");
        Assert.HasCount(2, entries.Where(e => e.RatingKey == "1000").ToList(), "Both viewings of the rewatched item should be reported!");
    }

    /// <summary>
    /// A server that ignores the paging parameters and keeps returning the same full history page
    /// does not loop forever even when the leading entry of that page carries no rating key
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceWithUnkeyedFirstEntryStopsOnNonAdvancingPage()
    {
        using var handler = new StubHttpMessageHandler();

        // A full 500-entry page whose first entry carries no rating key; the remaining 499 are
        // valid and none of them reach "since".
        const string firstEntry = """{ "viewedAt": 1700000000, "accountID": 4 }""";
        var restEntries = Enumerable.Range(0, 499)
                                    .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "viewedAt": {{1_699_999_999 - i}}, "accountID": 4 }""");
        var pageJson = $$"""{ "MediaContainer": { "Metadata": [ {{firstEntry}}, {{string.Join(",", restEntries)}} ] } }""";

        // Registered as a plain response rather than a sequence: every request to this path, no
        // matter its "X-Plex-Container-Start", is answered with the exact same full first page.
        handler.Responses["/status/sessions/history/all"] = pageJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var entries = await client.GetHistorySinceAsync(DateTimeOffset.UnixEpoch, 4, CancellationToken.None);

        Assert.HasCount(2, handler.Requests, "A non-advancing repeat should stop pagination after one retry even without a leading rating key!");
        Assert.HasCount(499, entries, "The unkeyed leading entry should be dropped, the rest of the first page kept!");
    }

    /// <summary>
    /// <c>null</c> entries of a history page are skipped and the valid entry is reported
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceSkipsNullEntries()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/status/sessions/history/all"] = """{"MediaContainer":{"Metadata":[null,{"ratingKey":"10","viewedAt":1767225600,"accountID":4},null]}}""";

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var entries = await client.GetHistorySinceAsync(DateTimeOffset.UnixEpoch, 4, CancellationToken.None);

        Assert.HasCount(1, entries, "Only the valid history entry should be reported!");
        Assert.AreEqual("10", entries[0].RatingKey, "The entry between the null elements should be mapped!");
    }

    /// <summary>
    /// A server that keeps returning the same full history page whose first element is <c>null</c>
    /// does not loop forever
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceWithNullFirstEntryStopsOnNonAdvancingPage()
    {
        using var handler = new StubHttpMessageHandler();

        var restEntries = Enumerable.Range(0, 499)
                                    .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "viewedAt": {{1_699_999_999 - i}}, "accountID": 4 }""");
        var pageJson = $$"""{ "MediaContainer": { "Metadata": [ null, {{string.Join(",", restEntries)}} ] } }""";

        handler.Responses["/status/sessions/history/all"] = pageJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var entries = await client.GetHistorySinceAsync(DateTimeOffset.UnixEpoch, 4, CancellationToken.None);

        Assert.HasCount(2, handler.Requests, "A non-advancing repeat should stop pagination after one retry with a null leading element!");
        Assert.HasCount(499, entries, "The null leading element should be dropped, the rest of the first page kept!");
    }

    /// <summary>
    /// <c>null</c> elements of a genre and an external id list are skipped
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    public async Task PlexClientGetMediaItemSkipsNullGenreAndGuidElements()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/12345"] = """
                                                       {"MediaContainer":{"Metadata":[{"ratingKey":"12345","type":"movie","title":"Heat",
                                                       "Genre":[null,{"tag":"Drama"}],"Guid":[null,{"id":"imdb://tt0113277"}]}]}}
                                                       """;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", CancellationToken.None);

        Assert.IsNotNull(item, "The movie should have been mapped!");
        Assert.HasCount(1, item.Genres, "Only the genre that is not null should be mapped!");
        Assert.AreEqual("Drama", item.Genres[0], "The genre behind the null element should be mapped!");
        Assert.HasCount(1, item.UniqueIds, "Only the external id that is not null should be mapped!");
        Assert.AreEqual("imdb", item.UniqueIds[0].Type, "The identifier type should be split off!");
        Assert.AreEqual("tt0113277", item.UniqueIds[0].Value, "The identifier value should be split off!");
        Assert.IsTrue(item.UniqueIds[0].IsDefault, "The only identifier should be the default one!");
    }

    /// <summary>
    /// Reading an external id with a query part creates no string that holds the value including the query part
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC2")]
    public async Task PlexClientGetMediaItemIdWithQueryCreatesNoIntermediateString()
    {
        const int fillerLength = 32768;

        var filler = new string('a', fillerLength);

        // The baseline id has no "://" and is dropped; a copy that still holds the query part costs about twice the filler's length in bytes
        var baseline = await MeasureMediaItemReadAsync("x?lang=" + filler);
        var measured = await MeasureMediaItemReadAsync("imdb://tt0113277?" + filler);

        Assert.AreEqual("tt0113277", measured.Item?.UniqueIds.SingleOrDefault()?.Value, "The value should end before the query part!");
        Assert.IsLessThan(fillerLength, measured.AllocatedBytes - baseline.AllocatedBytes, "No string holding the value with its query part should be created!");
    }

    /// <summary>
    /// The metadata of a movie is mapped completely
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetMediaItemMapsMovieMetadata()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/12345"] = MovieJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", CancellationToken.None);

        Assert.IsNotNull(item, "The movie should have been mapped!");
        Assert.AreEqual(MediaKind.Movie, item.Kind, "The media kind should be mapped!");
        Assert.AreEqual("Heat", item.Title, "The title should be mapped!");
        Assert.AreEqual(1995, item.Year, "The year should be mapped!");
        Assert.AreEqual("Warner Bros.", item.Studio, "The studio should be mapped!");
        Assert.AreEqual(171, item.RuntimeMinutes, "The runtime should be converted to minutes!");
        Assert.AreEqual("/data/Movies/Heat (1995)/Heat.mkv", item.FilePath, "The file path should be mapped!");
        Assert.HasCount(2, item.Genres, "Genres without tag should be dropped!");
        Assert.IsNotNull(item.Premiered, "The premiere date should be mapped!");
        Assert.IsNotNull(item.DateAdded, "The date added should be mapped!");
        Assert.IsTrue(item.Watch.Watched, "A positive view count should mark the item as watched!");
        Assert.AreEqual(2, item.Watch.PlayCount, "The play count should be mapped!");
        Assert.AreEqual(DateTimeOffset.FromUnixTimeSeconds(1700000000), item.Watch.LastPlayed, "The last playback should be mapped!");
    }

    /// <summary>
    /// The number of a season is taken from its own index and no episode number is set
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    public async Task PlexClientGetMediaItemMapsSeasonNumberOfSeason()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/777"] = """
                                                     {"MediaContainer":{"Metadata":[{"ratingKey":"777","type":"season","title":"Season 3",
                                                     "index":3,"parentIndex":9}]}}
                                                     """;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("777", CancellationToken.None);

        Assert.IsNotNull(item, "The season should have been mapped!");
        Assert.AreEqual(MediaKind.Season, item.Kind, "The media kind should be a season!");
        Assert.AreEqual(3, item.SeasonNumber, "The season number should be taken from the index!");
        Assert.IsNull(item.EpisodeNumber, "A season should carry no episode number!");
    }

    /// <summary>
    /// Metadata without runtime, genres, premiere date and view count maps to an unwatched item without those details
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    public async Task PlexClientGetMediaItemWithoutOptionalDetailsMapsDefaults()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/778"] = """
                                                     {"MediaContainer":{"Metadata":[{"ratingKey":"778","type":"movie","title":"Bare",
                                                     "duration":0,"originallyAvailableAt":"not a date"}]}}
                                                     """;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("778", CancellationToken.None);

        Assert.IsNotNull(item, "The movie should have been mapped!");
        Assert.IsNull(item.RuntimeMinutes, "A zero duration should not set a runtime!");
        Assert.IsNull(item.Premiered, "An unparsable premiere date should be ignored!");
        Assert.IsFalse(item.Watch.Watched, "A missing view count should leave the item unwatched!");
        Assert.AreEqual(0, item.Watch.PlayCount, "A missing view count should map to zero plays!");
    }

    /// <summary>
    /// External identifiers are split into type and value and the first one is the default
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    public async Task PlexClientGetMediaItemMapsUniqueIds()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/12345"] = MovieJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", CancellationToken.None);

        Assert.IsNotNull(item, "The movie should have been mapped!");
        Assert.HasCount(2, item.UniqueIds, "Identifiers without a scheme should be dropped!");
        Assert.AreEqual("imdb", item.UniqueIds[0].Type, "The identifier type should be split off!");
        Assert.AreEqual("tt0113277", item.UniqueIds[0].Value, "The query suffix should be stripped from the identifier!");
        Assert.IsTrue(item.UniqueIds[0].IsDefault, "The first identifier should be the default one!");
        Assert.AreEqual("tmdb", item.UniqueIds[1].Type, "The second identifier type should be split off!");
        Assert.AreEqual("949", item.UniqueIds[1].Value, "An identifier without a query part should keep its whole value!");
        Assert.IsFalse(item.UniqueIds[1].IsDefault, "Only the first identifier should be the default one!");
    }

    /// <summary>
    /// Identifiers without a type are dropped and the first one that is kept is the default
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    public async Task PlexClientGetMediaItemDroppedIdFirstMakesFirstKeptIdDefault()
    {
        var item = await ReadMovieAsync(""", "Guid": [ { "id": "broken" }, { "id": "://949" }, { "id": "tmdb://949" } ]""");

        Assert.HasCount(1, item.UniqueIds, "Identifiers without a separator or without a type should be dropped!");
        Assert.AreEqual("tmdb", item.UniqueIds[0].Type, "The identifier type should be split off!");
        Assert.AreEqual("949", item.UniqueIds[0].Value, "The identifier value should be split off!");
        Assert.IsTrue(item.UniqueIds[0].IsDefault, "The first kept identifier should be the default one!");
    }

    /// <summary>
    /// An identifier is split at its first scheme separator and the value ends at the first query marker behind it
    /// </summary>
    /// <param name="id">External identifier delivered by Plex</param>
    /// <param name="expectedType">Expected identifier type</param>
    /// <param name="expectedValue">Expected identifier value</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    [DataRow("imdb://", "imdb", "")]
    [DataRow("imdb://?lang=en", "imdb", "")]
    [DataRow("a?b://c://d?e?f", "a?b", "c://d")]
    public async Task PlexClientGetMediaItemSplitsIdAtFirstSeparators(string id, string expectedType, string expectedValue)
    {
        var item = await ReadMovieAsync($$""", "Guid": [ { "id": "{{id}}" } ]""");

        Assert.HasCount(1, item.UniqueIds, "An identifier with a type should be kept!");
        Assert.AreEqual(expectedType, item.UniqueIds[0].Type, "The type should end at the first scheme separator!");
        Assert.AreEqual(expectedValue, item.UniqueIds[0].Value, "The value should end at the first query marker behind the separator!");
        Assert.IsTrue(item.UniqueIds[0].IsDefault, "The only identifier should be the default one!");
    }

    /// <summary>
    /// A missing or empty identifier list and an element without identifier give no identifiers
    /// </summary>
    /// <param name="guidProperty">JSON of the identifier list property, with its leading comma</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    [DataRow("")]
    [DataRow(""", "Guid": []""")]
    [DataRow(""", "Guid": [ { } ]""")]
    public async Task PlexClientGetMediaItemWithoutUsableIdsHasNoUniqueIds(string guidProperty)
    {
        var item = await ReadMovieAsync(guidProperty);

        Assert.IsEmpty(item.UniqueIds, "No identifier should be mapped without a usable external id!");
    }

    /// <summary>
    /// A file path containing a null character is rejected rather than written to disk
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetMediaItemWithInvalidFilePathClearsFilePath()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/12345"] = InvalidFilePathJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", CancellationToken.None);

        Assert.IsNotNull(item, "The movie should still have been mapped!");
        Assert.IsNull(item.FilePath, "A file path containing a null character should be rejected!");
    }

    /// <summary>
    /// A file path exceeding the accepted maximum length is rejected rather than written to disk
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetMediaItemWithOverlongFilePathClearsFilePath()
    {
        using var handler = new StubHttpMessageHandler();

        var overlongPath = $"/data/Movies/{new string('a', 4200)}.mkv";
        var json = $$"""
                     {
                       "MediaContainer": {
                         "Metadata": [
                           {
                             "ratingKey": "12345",
                             "type": "movie",
                             "title": "Heat",
                             "Media": [ { "Part": [ { "file": "{{overlongPath}}" } ] } ]
                           }
                         ]
                       }
                     }
                     """;

        handler.Responses["/library/metadata/12345"] = json;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", CancellationToken.None);

        Assert.IsNotNull(item, "The movie should still have been mapped!");
        Assert.IsNull(item.FilePath, "An overlong file path should be rejected!");
    }

    /// <summary>
    /// Oversized text fields are truncated to a sane maximum length instead of being written unbounded
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetMediaItemWithOversizedTextFieldsTruncatesThem()
    {
        using var handler = new StubHttpMessageHandler();

        var oversizedTitle = new string('t', 600);
        var oversizedSummary = new string('s', 4100);
        var json = $$"""
                     {
                       "MediaContainer": {
                         "Metadata": [
                           {
                             "ratingKey": "12345",
                             "type": "movie",
                             "title": "{{oversizedTitle}}",
                             "summary": "{{oversizedSummary}}"
                           }
                         ]
                       }
                     }
                     """;

        handler.Responses["/library/metadata/12345"] = json;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", CancellationToken.None);

        Assert.IsNotNull(item, "The movie should still have been mapped!");
        Assert.AreEqual(512, item.Title.Length, "The title should be capped to the maximum short text length!");
        Assert.AreEqual(4000, item.Plot!.Length, "The plot should be capped to the maximum plot length!");
    }

    /// <summary>
    /// Truncating an oversized text field never splits a surrogate pair in two
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetMediaItemWithTitleEndingInSurrogatePairDoesNotSplitIt()
    {
        using var handler = new StubHttpMessageHandler();

        var oversizedTitle = new string('t', 511) + "\U0001F600";
        var json = $$"""
                     {
                       "MediaContainer": {
                         "Metadata": [
                           {
                             "ratingKey": "12345",
                             "type": "movie",
                             "title": "{{oversizedTitle}}"
                           }
                         ]
                       }
                     }
                     """;

        handler.Responses["/library/metadata/12345"] = json;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", CancellationToken.None);

        Assert.IsNotNull(item, "The movie should still have been mapped!");
        Assert.AreEqual(511, item.Title.Length, "The truncation should drop the whole surrogate pair rather than split it!");
        Assert.IsFalse(char.IsSurrogate(item.Title[^1]), "The truncated title should not end in a lone surrogate!");
    }

    /// <summary>
    /// An item carrying a rating key with control characters is skipped instead of being mapped
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetMediaItemWithInvalidRatingKeyReturnsNull()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/12345"] = InvalidRatingKeyJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", CancellationToken.None);

        Assert.IsNull(item, "An item with an invalid rating key should be skipped!");
    }

    /// <summary>
    /// An item carrying a rating key that exceeds the accepted maximum length is skipped instead of being mapped
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetMediaItemWithOverlongRatingKeyReturnsNull()
    {
        using var handler = new StubHttpMessageHandler();

        var overlongRatingKey = new string('1', 65);
        var json = $$"""
                     {
                       "MediaContainer": {
                         "Metadata": [
                           {
                             "ratingKey": "{{overlongRatingKey}}",
                             "type": "movie",
                             "title": "Heat"
                           }
                         ]
                       }
                     }
                     """;

        handler.Responses["/library/metadata/12345"] = json;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", CancellationToken.None);

        Assert.IsNull(item, "An item with an overlong rating key should be skipped!");
    }

    /// <summary>
    /// A null Media or Part element is treated like an element without any field: the item has no file path
    /// </summary>
    /// <param name="mediaJson">The JSON of the Media property</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DataRow("""[null]""", DisplayName = "null Media element")]
    [DataRow("""[{"Part":[null]}]""", DisplayName = "null Part element")]
    public async Task PlexClientGetMediaItemWithNullMediaOrPartElementReturnsItemWithoutFilePath(string mediaJson)
    {
        using var handler = new StubHttpMessageHandler();

        var json = $$"""
                     {
                       "MediaContainer": {
                         "Metadata": [
                           {
                             "ratingKey": "12345",
                             "type": "movie",
                             "title": "Heat",
                             "Media": {{mediaJson}}
                           }
                         ]
                       }
                     }
                     """;

        handler.Responses["/library/metadata/12345"] = json;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", CancellationToken.None);

        Assert.IsNotNull(item, "A null Media or Part element should not drop the item!");
        Assert.IsNull(item.FilePath, "A null Media or Part element should leave the file path empty!");
    }

    /// <summary>
    /// An empty metadata container yields no item
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetMediaItemWithoutMetadataReturnsNull()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/999"] = EmptyContainerJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("999", CancellationToken.None);

        Assert.IsNull(item, "An empty container should not yield an item!");
    }

    /// <summary>
    /// An unsuccessful response is surfaced to the caller
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetMediaItemOnErrorResponseThrows()
    {
        using var handler = new StubHttpMessageHandler();
        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        await Assert.ThrowsAsync<HttpRequestException>(async () => await client.GetMediaItemAsync("999", CancellationToken.None),
                                                       "An unsuccessful response should be surfaced to the caller!");
    }

    /// <summary>
    /// Episodes are mapped including their season and episode numbers
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetEpisodesMapsSeasonAndEpisodeNumbers()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/500/allLeaves"] = EpisodesJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var episodes = await client.GetEpisodesAsync("500", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(1, episodes, "The episode should have been mapped!");
        Assert.AreEqual(MediaKind.Episode, episodes[0].Kind, "The media kind should be mapped!");
        Assert.AreEqual(2, episodes[0].SeasonNumber, "The season number should be taken from the parent index!");
        Assert.AreEqual(1, episodes[0].EpisodeNumber, "The episode number should be taken from the index!");
        Assert.AreEqual("Breaking Bad", episodes[0].ShowTitle, "The show title should be mapped!");
        Assert.AreEqual("500", episodes[0].ShowRatingKey, "The show rating key should be mapped!");
        Assert.IsFalse(episodes[0].Watch.Watched, "An episode without view count should not be watched!");
    }

    /// <summary>
    /// An episode with an invalid show rating key still maps, but with a cleared show rating key
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetEpisodesWithInvalidShowRatingKeyClearsShowRatingKey()
    {
        using var handler = new StubHttpMessageHandler();

        const string json = """
                            {
                              "MediaContainer": {
                                "Metadata": [
                                  {
                                    "ratingKey": "501",
                                    "type": "episode",
                                    "title": "Pilot",
                                    "grandparentTitle": "Breaking Bad",
                                    "grandparentRatingKey": "5\n00"
                                  }
                                ]
                              }
                            }
                            """;

        handler.Responses["/library/metadata/500/allLeaves"] = json;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var episodes = await client.GetEpisodesAsync("500", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(1, episodes, "The episode should still have been mapped!");
        Assert.IsNull(episodes[0].ShowRatingKey, "An invalid show rating key should be dropped!");
    }

    /// <summary>
    /// The episodes request carries paging parameters bounding the container size
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetEpisodesSendsContainerPaging()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/500/allLeaves"] = EpisodesJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        await client.GetEpisodesAsync("500", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(1, handler.Requests, "A single, incomplete page should not trigger a further request!");
        Assert.Contains("X-Plex-Container-Start=0", handler.Requests[0], "The first request should start at offset zero!");
        Assert.Contains("X-Plex-Container-Size=200", handler.Requests[0], "The request should bound the page size!");
    }

    /// <summary>
    /// A full first page of episodes is followed by a second page instead of being silently truncated
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetEpisodesPagesBeyondFirstFullPage()
    {
        using var handler = new StubHttpMessageHandler();

        // Page 1: a full 200-entry page.
        var firstPageEntries = Enumerable.Range(0, 200)
                                         .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "type": "episode", "grandparentRatingKey": "500" }""");
        var firstPageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", firstPageEntries)}} ] } }""";

        // Page 2: a single entry, ending the pagination.
        const string secondPageJson = """
                                      {
                                        "MediaContainer": {
                                          "Metadata": [
                                            { "ratingKey": "2000", "type": "episode", "grandparentRatingKey": "500" }
                                          ]
                                        }
                                      }
                                      """;

        handler.ResponseSequences["/library/metadata/500/allLeaves"] = new Queue<string>([firstPageJson, secondPageJson]);

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var episodes = await client.GetEpisodesAsync("500", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(2, handler.Requests, "A full first page should trigger a second, paged request!");
        Assert.Contains("X-Plex-Container-Start=0", handler.Requests[0], "The first request should start at offset zero!");
        Assert.Contains("X-Plex-Container-Start=200", handler.Requests[1], "The second request should start after the first page!");
        Assert.HasCount(201, episodes, "Episodes from both pages should be reported, not silently truncated at the container size!");
    }

    /// <summary>
    /// Library items are mapped and a missing metadata list yields an empty result
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibraryItemsMapsMetadata()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/sections/1/all"] = MovieJson;
        handler.Responses["/library/sections/9/all"] = EmptyContainerJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var items = await client.GetLibraryItemsAsync("1", CancellationToken.None).ToListAsync(CancellationToken.None);
        var empty = await client.GetLibraryItemsAsync("9", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(1, items, "The library item should have been mapped!");
        Assert.AreEqual("Heat", items[0].Title, "The title should be mapped!");
        Assert.IsEmpty(empty, "An empty container should be reported as an empty list!");
    }

    /// <summary>
    /// An item with an invalid rating key is skipped rather than being included in the mapped list
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibraryItemsSkipsItemsWithInvalidRatingKey()
    {
        using var handler = new StubHttpMessageHandler();

        const string json = """
                            {
                              "MediaContainer": {
                                "Metadata": [
                                  { "ratingKey": "12345", "type": "movie", "title": "Heat" },
                                  { "ratingKey": "12\n345", "type": "movie", "title": "Broken" }
                                ]
                              }
                            }
                            """;

        handler.Responses["/library/sections/1/all"] = json;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var items = await client.GetLibraryItemsAsync("1", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(1, items, "Only the item with a valid rating key should be reported!");
        Assert.AreEqual("Heat", items[0].Title, "The valid item should have been mapped!");
    }

    /// <summary>
    /// <c>null</c> elements of a library page are skipped with the rating-key warning
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibraryItemsSkipsNullElements()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/sections/1/all"] = """{"MediaContainer":{"Metadata":[null,{"ratingKey":"12345","type":"movie","title":"Heat"},null]}}""";

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var items = await client.GetLibraryItemsAsync("1", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(1, items, "Only the valid item should be reported!");
        Assert.AreEqual("Heat", items[0].Title, "The item between the null elements should be mapped!");
        Assert.HasCount(2, logger.Warnings, "Each null element should log one warning!");
        Assert.AreEqual("Skipping a Plex item with a missing or invalid rating key", logger.Warnings[0].Message, "The warning should carry the rating-key text!");
        Assert.AreEqual("Skipping a Plex item with a missing or invalid rating key", logger.Warnings[1].Message, "The second warning should carry the rating-key text!");
    }

    /// <summary>
    /// The library items request carries paging parameters bounding the container size
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibraryItemsSendsContainerPaging()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/sections/1/all"] = MovieJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        await client.GetLibraryItemsAsync("1", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(1, handler.Requests, "A single, incomplete page should not trigger a further request!");
        Assert.Contains("X-Plex-Container-Start=0", handler.Requests[0], "The first request should start at offset zero!");
        Assert.Contains("X-Plex-Container-Size=200", handler.Requests[0], "The request should bound the page size!");
    }

    /// <summary>
    /// A full first page of library items is followed by a second page instead of being silently truncated
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibraryItemsPagesBeyondFirstFullPage()
    {
        using var handler = new StubHttpMessageHandler();

        // Page 1: a full 200-entry page.
        var firstPageEntries = Enumerable.Range(0, 200)
                                         .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "type": "movie" }""");
        var firstPageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", firstPageEntries)}} ] } }""";

        // Page 2: a single entry, ending the pagination.
        const string secondPageJson = """
                                      {
                                        "MediaContainer": {
                                          "Metadata": [
                                            { "ratingKey": "2000", "type": "movie" }
                                          ]
                                        }
                                      }
                                      """;

        handler.ResponseSequences["/library/sections/1/all"] = new Queue<string>([firstPageJson, secondPageJson]);

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var items = await client.GetLibraryItemsAsync("1", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(2, handler.Requests, "A full first page should trigger a second, paged request!");
        Assert.Contains("X-Plex-Container-Start=0", handler.Requests[0], "The first request should start at offset zero!");
        Assert.Contains("X-Plex-Container-Start=200", handler.Requests[1], "The second request should start after the first page!");
        Assert.HasCount(201, items, "Items from both pages should be reported, not silently truncated at the container size!");
    }

    /// <summary>
    /// Library items are streamed page by page: the second page is not requested until the caller has actually
    /// consumed the first one, instead of every page being fetched and materialized up front
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibraryItemsDoesNotRequestNextPageBeforeFirstIsConsumed()
    {
        using var handler = new StubHttpMessageHandler();

        // Page 1: a full 200-entry page.
        var firstPageEntries = Enumerable.Range(0, 200)
                                         .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "type": "movie" }""");
        var firstPageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", firstPageEntries)}} ] } }""";

        // Page 2: a single entry, ending the pagination.
        const string secondPageJson = """
                                      {
                                        "MediaContainer": {
                                          "Metadata": [
                                            { "ratingKey": "2000", "type": "movie" }
                                          ]
                                        }
                                      }
                                      """;

        handler.ResponseSequences["/library/sections/1/all"] = new Queue<string>([firstPageJson, secondPageJson]);

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        await using var enumerator = client.GetLibraryItemsAsync("1", CancellationToken.None).GetAsyncEnumerator(_testContext.CancellationToken);

        var hasFirstItem = await enumerator.MoveNextAsync();

        Assert.IsTrue(hasFirstItem, "The first item of the first page should be available!");
        Assert.HasCount(1, handler.Requests, "Only the first page should have been requested before its items are consumed!");
    }

    /// <summary>
    /// A server that ignores the paging parameters and keeps returning the same full library page
    /// does not loop forever
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibraryItemsStopsOnNonAdvancingPage()
    {
        using var handler = new StubHttpMessageHandler();

        // A full 200-entry page; a well-behaved server would be asked for a further page.
        var pageEntries = Enumerable.Range(0, 200)
                                    .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "type": "movie" }""");
        var pageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", pageEntries)}} ] } }""";

        // Registered as a plain response rather than a sequence: every request to this path, no
        // matter its "X-Plex-Container-Start", is answered with the exact same full first page.
        handler.Responses["/library/sections/1/all"] = pageJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var items = await client.GetLibraryItemsAsync("1", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(2, handler.Requests, "A non-advancing repeat of the first page should stop pagination after one retry!");
        Assert.HasCount(200, items, "Only the items from the first page should be reported, not duplicated!");
    }

    /// <summary>
    /// A server that keeps returning the same full library page whose first entry has no rating key (or is
    /// <c>null</c>) does not loop forever
    /// </summary>
    /// <param name="firstEntry">JSON of the first entry of the page</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DataRow("""{ "type": "movie" }""")]
    [DataRow("null")]
    public async Task PlexClientGetLibraryItemsWithUnkeyedFirstEntryStopsOnNonAdvancingPage(string firstEntry)
    {
        using var handler = new StubHttpMessageHandler();

        var pageEntries = Enumerable.Range(0, 199)
                                    .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "type": "movie" }""")
                                    .Prepend(firstEntry);
        var pageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", pageEntries)}} ] } }""";

        // Three copies and no plain response: a client that keeps paging fails on the 404 of the fourth request.
        handler.ResponseSequences["/library/sections/1/all"] = new Queue<string>([pageJson, pageJson, pageJson]);

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var items = await client.GetLibraryItemsAsync("1", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(2, handler.Requests, "A repeated page led by an unkeyed entry should stop pagination after one retry!");
        Assert.HasCount(199, items, "Only the keyed items of the first page should be reported, once!");
        Assert.HasCount(2, logger.Warnings, "The unkeyed entry and the repeated page should log one warning each!");
        Assert.AreEqual("Skipping a Plex item with a missing or invalid rating key", logger.Warnings[0].Message, "The unkeyed entry of the first page should be reported first!");
        Assert.AreEqual("Plex server returned a non-advancing page for /library/sections/1/all, stopping pagination", logger.Warnings[1].Message, "The repeated page should be reported second!");
    }

    /// <summary>
    /// A server that keeps returning the same full episode page whose first entry has no rating key (or is
    /// <c>null</c>) does not loop forever
    /// </summary>
    /// <param name="firstEntry">JSON of the first entry of the page</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DataRow("""{ "type": "episode" }""")]
    [DataRow("null")]
    public async Task PlexClientGetEpisodesWithUnkeyedFirstEntryStopsOnNonAdvancingPage(string firstEntry)
    {
        using var handler = new StubHttpMessageHandler();

        var pageEntries = Enumerable.Range(0, 199)
                                    .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "type": "episode", "grandparentRatingKey": "500" }""")
                                    .Prepend(firstEntry);
        var pageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", pageEntries)}} ] } }""";

        // Three copies and no plain response: a client that keeps paging fails on the 404 of the fourth request.
        handler.ResponseSequences["/library/metadata/500/allLeaves"] = new Queue<string>([pageJson, pageJson, pageJson]);

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var episodes = await client.GetEpisodesAsync("500", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(2, handler.Requests, "A repeated episode page led by an unkeyed entry should stop pagination after one retry!");
        Assert.HasCount(199, episodes, "Only the keyed episodes of the first page should be reported, once!");
    }

    /// <summary>
    /// A different library page led by an unkeyed entry is not taken as a repeat of the previous page
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetLibraryItemsWithUnkeyedFirstEntryOnNextPageKeepsPaging()
    {
        using var handler = new StubHttpMessageHandler();

        var firstPageEntries = Enumerable.Range(0, 200)
                                         .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "type": "movie" }""");
        var firstPageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", firstPageEntries)}} ] } }""";

        var secondPageEntries = Enumerable.Range(0, 199)
                                          .Select(i => $$"""{ "ratingKey": "{{2000 + i}}", "type": "movie" }""")
                                          .Prepend("""{ "type": "movie" }""");
        var secondPageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", secondPageEntries)}} ] } }""";

        const string thirdPageJson = """
                                     { "MediaContainer": { "Metadata": [
                                         { "ratingKey": "3000", "type": "movie" },
                                         { "ratingKey": "3001", "type": "movie" }
                                     ] } }
                                     """;

        handler.ResponseSequences["/library/sections/1/all"] = new Queue<string>([firstPageJson, secondPageJson, thirdPageJson]);

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var items = await client.GetLibraryItemsAsync("1", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(3, handler.Requests, "A different page led by an unkeyed entry should not stop pagination!");
        Assert.HasCount(401, items, "All keyed items of the three pages should be reported!");
    }

    /// <summary>
    /// The real history sample maps the string-typed <c>librarySectionID</c> of each entry to its section key
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceSampleMapsLibrarySectionKey()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/status/sessions/history/all"] = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "Plex", "history.json"), _testContext.CancellationToken);

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var entries = await client.GetHistorySinceAsync(DateTimeOffset.UnixEpoch, 1, CancellationToken.None);
        var movie = entries.Single(entry => entry.RatingKey == "1001");
        var episode = entries.Single(entry => entry.RatingKey == "2003");

        Assert.AreEqual("1", movie.LibrarySectionKey, "The movie entry should carry the section key of its library!");
        Assert.AreEqual("7", episode.LibrarySectionKey, "The episode entry should carry the section key of its library!");
    }

    /// <summary>
    /// A history entry without <c>librarySectionID</c> maps to a <c>null</c> section key
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceEntryWithoutLibrarySectionHasNullKey()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/status/sessions/history/all"] = HistoryJson;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var entries = await client.GetHistorySinceAsync(DateTimeOffset.UnixEpoch, 4, CancellationToken.None);

        Assert.IsNotEmpty(entries, "The history entries should have been read!");
        Assert.IsTrue(entries.All(entry => entry.LibrarySectionKey is null), "An entry without a library section should have no section key!");
    }

    /// <summary>
    /// A non-numeric <c>librarySectionID</c> fails the history request
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceNonNumericLibrarySectionThrowsJsonException()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/status/sessions/history/all"] = """
                                                            {
                                                              "MediaContainer": {
                                                                "Metadata": [
                                                                  { "ratingKey": "10", "viewedAt": 1767225600, "accountID": 4, "librarySectionID": "x" }
                                                                ]
                                                              }
                                                            }
                                                            """;

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        await Assert.ThrowsAsync<JsonException>(async () => await client.GetHistorySinceAsync(DateTimeOffset.UnixEpoch, 4, CancellationToken.None),
                                                "A library section id that is not a number should fail the history request!");
    }

    /// <summary>
    /// The real metadata samples, which carry a numeric <c>librarySectionID</c>, still map to the expected kind and file path
    /// </summary>
    /// <param name="fileName">Name of the sample file</param>
    /// <param name="ratingKey">Rating key the sample is served for</param>
    /// <param name="expectedKind">Expected media kind</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DataRow("metadata-movie.json", "1001", MediaKind.Movie)]
    [DataRow("metadata-episode.json", "2003", MediaKind.Episode)]
    public async Task PlexClientGetMediaItemSampleMapsKindAndFilePath(string fileName, string ratingKey, MediaKind expectedKind)
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses[$"/library/metadata/{ratingKey}"] = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "Plex", fileName), _testContext.CancellationToken);

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync(ratingKey, CancellationToken.None);

        Assert.IsNotNull(item, "The sample should have been mapped to an item!");
        Assert.AreEqual(expectedKind, item.Kind, "The media kind of the sample should be mapped!");
        Assert.IsFalse(string.IsNullOrEmpty(item.FilePath), "The file path of the sample should be mapped!");
    }

    /// <summary>
    /// A history entry whose rating key fails the key rule is dropped with a warning that carries no Plex value,
    /// the entries around it are still returned
    /// </summary>
    /// <param name="key">Hostile rating key</param>
    /// <param name="intended">Part of the key the case is about</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DynamicData(nameof(HostileKeys))]
    public async Task PlexClientGetHistorySinceSkipsEntryWithInvalidRatingKey(string key, string intended)
    {
        Assert.Contains(intended, key, "The hostile key should still contain the character the case is about!");

        using var handler = new StubHttpMessageHandler();

        var json = $$"""
                     { "MediaContainer": { "Metadata": [
                       { "ratingKey": "10", "viewedAt": 1767225600, "accountID": 4 },
                       { "ratingKey": {{JsonSerializer.Serialize(key)}}, "viewedAt": 1767225700, "accountID": 4 },
                       { "ratingKey": "11", "viewedAt": 1767225800, "accountID": 4 }
                     ] } }
                     """;

        handler.Responses["/status/sessions/history/all"] = json;

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var entries = await client.GetHistorySinceAsync(DateTimeOffset.FromUnixTimeSeconds(1767139200), 4, CancellationToken.None);

        Assert.HasCount(2, entries, "Only the entries with a valid rating key should be reported!");
        Assert.AreEqual("10", entries[0].RatingKey, "The valid entry before the hostile one should be reported!");
        Assert.AreEqual("11", entries[1].RatingKey, "The valid entry after the hostile one should be reported!");
        Assert.HasCount(1, logger.Warnings, "Exactly one warning should be logged for the dropped entry!");
        Assert.AreEqual("Skipping a Plex history entry with an invalid rating key", logger.Warnings[0].Message, "The warning should carry the exact text without the key!");
    }

    /// <summary>
    /// A full page whose last entry is at "since" and carries an invalid rating key still stops pagination
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceInvalidRatingKeyAtSinceStopsPaging()
    {
        using var handler = new StubHttpMessageHandler();

        var since = DateTimeOffset.FromUnixTimeSeconds(1_600_000_000);

        var newerEntries = Enumerable.Range(0, 499)
                                     .Select(i => $$"""{ "ratingKey": "{{1000 + i}}", "viewedAt": {{1_600_000_500 - i}}, "accountID": 4 }""");
        var pageJson = $$"""{ "MediaContainer": { "Metadata": [ {{string.Join(",", newerEntries)}}, { "ratingKey": "1/2", "viewedAt": 1600000000, "accountID": 4 } ] } }""";

        // Served only once: a second request would fail loudly instead of looping.
        handler.ResponseSequences["/status/sessions/history/all"] = new Queue<string>([pageJson]);

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var entries = await client.GetHistorySinceAsync(since, 4, CancellationToken.None);

        Assert.HasCount(1, handler.Requests, "An entry at \"since\" should stop pagination even with an invalid rating key!");
        Assert.HasCount(499, entries, "Only the entries newer than \"since\" should be reported!");
        Assert.IsEmpty(logger.Warnings, "An entry that is not newer than \"since\" should not be validated or logged!");
    }

    /// <summary>
    /// An entry of another account with an invalid rating key is dropped silently, without a warning
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task PlexClientGetHistorySinceInvalidRatingKeyOfOtherAccountIsSkippedWithoutWarning()
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/status/sessions/history/all"] = """
                                                            { "MediaContainer": { "Metadata": [
                                                              { "ratingKey": "1/2", "viewedAt": 1767225700, "accountID": 5 },
                                                              { "ratingKey": "10", "viewedAt": 1767225800, "accountID": 4 }
                                                            ] } }
                                                            """;

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var entries = await client.GetHistorySinceAsync(DateTimeOffset.FromUnixTimeSeconds(1767139200), 4, CancellationToken.None);

        Assert.HasCount(1, entries, "Only the entry of the requested account should be reported!");
        Assert.AreEqual("10", entries[0].RatingKey, "The entry of the requested account should be reported!");
        Assert.IsEmpty(logger.Warnings, "An entry of another account should not be logged!");
    }

    /// <summary>
    /// A library whose key fails the key rule is dropped with a warning that carries no Plex value
    /// </summary>
    /// <param name="key">Hostile library key</param>
    /// <param name="intended">Part of the key the case is about</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DynamicData(nameof(HostileKeys))]
    public async Task PlexClientGetLibrariesSkipsLibraryWithInvalidKey(string key, string intended)
    {
        Assert.Contains(intended, key, "The hostile key should still contain the character the case is about!");

        using var handler = new StubHttpMessageHandler();

        var json = $$"""
                     { "MediaContainer": { "Directory": [
                       { "key": {{JsonSerializer.Serialize(key)}}, "title": "Hostile", "type": "movie" },
                       { "key": "1", "title": "Movies", "type": "movie" }
                     ] } }
                     """;

        handler.Responses["/library/sections"] = json;

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var libraries = await client.GetLibrariesAsync(CancellationToken.None);

        Assert.HasCount(1, libraries, "Only the library with a valid key should be reported!");
        Assert.AreEqual("1", libraries[0].Key, "The valid library should be reported!");
        Assert.HasCount(1, logger.Warnings, "Exactly one warning should be logged for the dropped library!");
        Assert.AreEqual("Skipping a Plex library with an invalid key", logger.Warnings[0].Message, "The warning should carry the exact text without the key!");
    }

    /// <summary>
    /// A library item whose rating key fails the key rule is skipped with the existing warning
    /// </summary>
    /// <param name="key">Hostile rating key</param>
    /// <param name="intended">Part of the key the case is about</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DynamicData(nameof(HostileKeys))]
    public async Task PlexClientGetLibraryItemsSkipsItemsWithRatingKeyOutsideAllowList(string key, string intended)
    {
        Assert.Contains(intended, key, "The hostile key should still contain the character the case is about!");

        using var handler = new StubHttpMessageHandler();

        var json = $$"""
                     { "MediaContainer": { "Metadata": [
                       { "ratingKey": "12345", "type": "movie", "title": "Heat" },
                       { "ratingKey": {{JsonSerializer.Serialize(key)}}, "type": "movie", "title": "Broken" }
                     ] } }
                     """;

        handler.Responses["/library/sections/1/all"] = json;

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var items = await client.GetLibraryItemsAsync("1", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(1, items, "Only the item with an allow-listed rating key should be reported!");
        Assert.AreEqual("Heat", items[0].Title, "The valid item should have been mapped!");
        Assert.HasCount(1, logger.Warnings, "Exactly one warning should be logged for the skipped item!");
        Assert.AreEqual("Skipping a Plex item with a missing or invalid rating key", logger.Warnings[0].Message, "The existing rating-key warning should be logged!");
    }

    /// <summary>
    /// An episode whose show rating key fails the key rule keeps its data but loses the show rating key
    /// </summary>
    /// <param name="key">Hostile show rating key</param>
    /// <param name="intended">Part of the key the case is about</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DynamicData(nameof(HostileKeys))]
    public async Task PlexClientGetEpisodesWithShowRatingKeyOutsideAllowListClearsShowRatingKey(string key, string intended)
    {
        Assert.Contains(intended, key, "The hostile key should still contain the character the case is about!");

        using var handler = new StubHttpMessageHandler();

        var json = $$"""
                     { "MediaContainer": { "Metadata": [
                       { "ratingKey": "501", "type": "episode", "title": "Pilot", "grandparentTitle": "Breaking Bad", "grandparentRatingKey": {{JsonSerializer.Serialize(key)}} }
                     ] } }
                     """;

        handler.Responses["/library/metadata/500/allLeaves"] = json;

        using var httpClient = CreateHttpClient(handler);

        var logger = new RecordingPlexClientLogger();
        var client = CreateClient(httpClient, logger: logger);

        var episodes = await client.GetEpisodesAsync("500", CancellationToken.None).ToListAsync(CancellationToken.None);

        Assert.HasCount(1, episodes, "The episode should still have been mapped!");
        Assert.IsNull(episodes[0].ShowRatingKey, "A show rating key outside the allow-list should be dropped!");
        Assert.HasCount(1, logger.Warnings, "Exactly one warning should be logged for the dropped show rating key!");
    }

    /// <summary>
    /// Keys of the allowed alphabet and the maximum length are accepted as item rating keys
    /// </summary>
    /// <param name="key">Allow-listed rating key</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DataRow("aZ09-_")]
    [DataRow("1111111111111111111111111111111111111111111111111111111111111111")]
    public async Task PlexClientGetMediaItemWithAllowListedRatingKeyMapsItem(string key)
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses[$"/library/metadata/{key}"] = $$"""{ "MediaContainer": { "Metadata": [ { "ratingKey": {{JsonSerializer.Serialize(key)}}, "type": "movie", "title": "Heat" } ] } }""";

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync(key, CancellationToken.None);

        Assert.IsNotNull(item, "An item with an allow-listed rating key should be mapped!");
        Assert.AreEqual(key, item.RatingKey, "The rating key should be mapped unchanged!");
    }

    /// <summary>
    /// A rating key that fails the key rule is refused by <see cref="PlexClient.GetMediaItemAsync"/> before any request
    /// </summary>
    /// <param name="key">Invalid rating key</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DynamicData(nameof(HostileKeysAndEmpty))]
    public async Task PlexClientGetMediaItemWithInvalidKeyThrowsWithoutRequest(string key)
    {
        using var handler = new StubHttpMessageHandler();
        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var exception = await Assert.ThrowsExactlyAsync<ArgumentException>(() => client.GetMediaItemAsync(key, CancellationToken.None), "An invalid key should be refused!");

        AssertKeyRefusal(exception, "ratingKey", key);
        Assert.IsEmpty(handler.Requests, "No request should be sent for an invalid key!");
    }

    /// <summary>
    /// A show rating key that fails the key rule is refused by <see cref="PlexClient.GetEpisodesAsync"/> before any request
    /// </summary>
    /// <param name="key">Invalid show rating key</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DynamicData(nameof(HostileKeysAndEmpty))]
    public async Task PlexClientGetEpisodesWithInvalidKeyThrowsWithoutRequest(string key)
    {
        using var handler = new StubHttpMessageHandler();
        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var exception = await Assert.ThrowsExactlyAsync<ArgumentException>(async () => await client.GetEpisodesAsync(key, CancellationToken.None).ToListAsync(CancellationToken.None), "An invalid key should be refused!");

        AssertKeyRefusal(exception, "showRatingKey", key);
        Assert.IsEmpty(handler.Requests, "No request should be sent for an invalid key!");
    }

    /// <summary>
    /// A library key that fails the key rule is refused by <see cref="PlexClient.GetLibraryItemsAsync"/> before any request
    /// </summary>
    /// <param name="key">Invalid library key</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DynamicData(nameof(HostileKeysAndEmpty))]
    public async Task PlexClientGetLibraryItemsWithInvalidKeyThrowsWithoutRequest(string key)
    {
        using var handler = new StubHttpMessageHandler();
        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var exception = await Assert.ThrowsExactlyAsync<ArgumentException>(async () => await client.GetLibraryItemsAsync(key, CancellationToken.None).ToListAsync(CancellationToken.None), "An invalid key should be refused!");

        AssertKeyRefusal(exception, "libraryKey", key);
        Assert.IsEmpty(handler.Requests, "No request should be sent for an invalid key!");
    }

    /// <summary>
    /// Hostile key forms with the part each one is about; characters that an escape could lose are built at run time
    /// </summary>
    /// <returns>The test rows</returns>
    private static IEnumerable<object[]> HostileKeys()
    {
        var backslash = char.ConvertFromUtf32(0x5C);
        var lineFeed = char.ConvertFromUtf32(0x0A);
        var arabicDigit = char.ConvertFromUtf32(0x0661);
        var fullWidthDigit = char.ConvertFromUtf32(0xFF11);
        var accentedLetter = char.ConvertFromUtf32(0xE9);
        var overlong = new string('1', 65);

        return [
                   ["1/2", "/"],
                   ["1/../../accounts", "/../"],
                   [".", "."],
                   ["..", ".."],
                   [$"1{backslash}2", backslash],
                   ["1?X-Plex-Container-Size=100000", "?"],
                   ["1#", "#"],
                   ["1%2F2", "%"],
                   ["1&a=b", "&"],
                   ["1;a", ";"],
                   ["1:2", ":"],
                   ["1.2", "."],
                   ["1 2", " "],
                   [$"1{lineFeed}2", lineFeed],
                   [$"1{arabicDigit}", arabicDigit],
                   [$"1{fullWidthDigit}", fullWidthDigit],
                   [accentedLetter, accentedLetter],
                   [overlong, overlong]
               ];
    }

    /// <summary>
    /// Hostile key forms and the empty key
    /// </summary>
    /// <returns>The test rows</returns>
    private static IEnumerable<object[]> HostileKeysAndEmpty()
    {
        return HostileKeys().Select(row => new[] { row[0] }).Append([string.Empty]);
    }

    /// <summary>
    /// Assert that the exception is the refusal of an invalid key and does not carry the key
    /// </summary>
    /// <param name="exception">Thrown exception</param>
    /// <param name="paramName">Expected parameter name</param>
    /// <param name="key">Refused key</param>
    private static void AssertKeyRefusal(ArgumentException exception, string paramName, string key)
    {
        Assert.AreEqual(paramName, exception.ParamName, "The parameter name should be reported!");
        Assert.StartsWith("The key is not a valid Plex key", exception.Message, "The message should be the fixed text!");

        if (key.Length > 0)
        {
            Assert.DoesNotContain(key, exception.Message, "The message should not carry the key!");
        }
    }

    /// <summary>
    /// Create an HTTP client bound to the given handler
    /// </summary>
    /// <param name="handler">Handler serving the responses</param>
    /// <returns>The HTTP client</returns>
    private static HttpClient CreateHttpClient(StubHttpMessageHandler handler)
    {
        return new HttpClient(handler, disposeHandler: false)
               {
                   BaseAddress = new Uri("http://plex.test")
               };
    }

    /// <summary>
    /// Create a Plex client using the given HTTP client and options
    /// </summary>
    /// <param name="httpClient">HTTP client</param>
    /// <param name="options">Plex options, or <c>null</c> for the defaults</param>
    /// <param name="logger">Logger, or <c>null</c> for a logger that discards all entries</param>
    /// <returns>The Plex client under test</returns>
    private static PlexClient CreateClient(HttpClient httpClient, PlexOptions? options = null, ILogger<PlexClient>? logger = null)
    {
        return new PlexClient(new FakeHttpClientFactory(httpClient), logger ?? NullLogger<PlexClient>.Instance, Options.Create(options ?? new PlexOptions()));
    }

    /// <summary>
    /// Read a movie that carries the given additional properties
    /// </summary>
    /// <param name="additionalProperties">JSON of further properties of the movie, each with its leading comma</param>
    /// <returns>The mapped movie</returns>
    private async Task<MediaItem> ReadMovieAsync(string additionalProperties)
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/12345"] = $$"""{ "MediaContainer": { "Metadata": [ { "ratingKey": "12345", "type": "movie"{{additionalProperties}} } ] } }""";

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);

        var item = await client.GetMediaItemAsync("12345", _testContext.CancellationToken);

        Assert.IsNotNull(item, "The movie should have been mapped!");

        return item;
    }

    /// <summary>
    /// Read a movie with one external id several times and measure the smallest number of bytes a read allocates
    /// </summary>
    /// <param name="id">External id of the movie, usable inside a JSON string</param>
    /// <returns>The smallest number of allocated bytes and the item of the last read</returns>
    private async Task<(long AllocatedBytes, MediaItem? Item)> MeasureMediaItemReadAsync(string id)
    {
        using var handler = new StubHttpMessageHandler();

        handler.Responses["/library/metadata/12345"] = $$"""{ "MediaContainer": { "Metadata": [ { "ratingKey": "12345", "type": "movie", "Guid": [ { "id": "{{id}}" } ] } ] } }""";

        using var httpClient = CreateHttpClient(handler);

        var client = CreateClient(httpClient);
        var minimum = long.MaxValue;
        MediaItem? item = null;

        // The first read of a process allocates far more, so only the smallest of several reads counts
        for (var run = 0; run < 10; run++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var task = client.GetMediaItemAsync("12345", _testContext.CancellationToken);
            var after = GC.GetAllocatedBytesForCurrentThread();

            Assert.IsTrue(task.IsCompleted, "The stubbed read should complete on this thread, else the allocation counter misses a part of it!");

            minimum = Math.Min(minimum, after - before);
            item = await task;
        }

        return (minimum, item);
    }

    #endregion // Methods
}