using System.Text.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using PlexToJellyfinSync.Core.Models;

namespace PlexToJellyfinSync.Tests;

/// <summary>
/// Tests for <see cref="HealthEndpoint"/>
/// </summary>
[TestClass]
public sealed class HealthEndpointTests
{
    #region Fields

    /// <summary>
    /// Names of the properties the health endpoint writes, in ordinal order
    /// </summary>
    private static readonly string[] _expectedNames = ["errors", "isRunning", "lastPollAt", "lastReconcileAt", "plexConnected", "status"];

    /// <summary>
    /// Test context of the running test
    /// </summary>
    private readonly TestContext _testContext;

    #endregion // Fields

    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="HealthEndpointTests"/> class
    /// </summary>
    /// <param name="testContext">Test context of the running test</param>
    public HealthEndpointTests(TestContext testContext)
    {
        _testContext = testContext;
    }

    #endregion // Constructors

    #region Methods

    /// <summary>
    /// The health handler writes exactly the six documented properties, taken from the status snapshot
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC2")]
    public async Task HealthEndpointHandleGetHealthWritesSnapshotAsJson()
    {
        var lastPollAt = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        var lastReconcileAt = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
        var status = new FakeSyncStatusProvider
                     {
                         Snapshot = new SyncStatusViewData
                                    {
                                        PlexConnected = true,
                                        IsRunning = true,
                                        LastPollAt = lastPollAt,
                                        LastReconcileAt = lastReconcileAt,
                                        Errors = 7
                                    }
                     };
        var services = new ServiceCollection().AddLogging()
                                              .BuildServiceProvider();
        var context = new DefaultHttpContext
                      {
                          RequestServices = services
                      };

        using var body = new MemoryStream();

        context.Response.Body = body;

        var result = HealthEndpoint.HandleGetHealth(status);

        await result.ExecuteAsync(context);

        body.Seek(0, SeekOrigin.Begin);

        using var document = await JsonDocument.ParseAsync(body, cancellationToken: _testContext.CancellationToken);

        var root = document.RootElement;
        var names = root.EnumerateObject()
                        .Select(property => property.Name)
                        .Order(StringComparer.Ordinal)
                        .ToList();

        Assert.AreSequenceEqual(_expectedNames, names, "Exactly the six documented properties are written");
        Assert.AreEqual("ok", root.GetProperty("status").GetString(), "status is the constant ok");
        Assert.IsTrue(root.GetProperty("plexConnected").GetBoolean(), "plexConnected comes from the snapshot");
        Assert.IsTrue(root.GetProperty("isRunning").GetBoolean(), "isRunning comes from the snapshot");
        Assert.AreEqual(lastPollAt, root.GetProperty("lastPollAt").GetDateTimeOffset(), "lastPollAt comes from the snapshot");
        Assert.AreEqual(lastReconcileAt, root.GetProperty("lastReconcileAt").GetDateTimeOffset(), "lastReconcileAt comes from the snapshot");
        Assert.AreEqual(7, root.GetProperty("errors").GetInt64(), "errors comes from the snapshot");
    }

    #endregion // Methods
}