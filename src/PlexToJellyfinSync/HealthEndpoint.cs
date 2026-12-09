using PlexToJellyfinSync.Core.Abstractions;

namespace PlexToJellyfinSync;

/// <summary>
/// Request handlers for the health endpoint
/// </summary>
public static class HealthEndpoint
{
    #region Static methods

    /// <summary>
    /// Handle a GET request for the health endpoint
    /// </summary>
    /// <param name="status">Provider of the current sync status</param>
    /// <returns>The health result</returns>
    public static IResult HandleGetHealth(ISyncStatusProvider status)
    {
        var snapshot = status.GetSnapshot();

        return Results.Json(new
                            {
                                status = "ok",
                                plexConnected = snapshot.PlexConnected,
                                isRunning = snapshot.IsRunning,
                                lastPollAt = snapshot.LastPollAt,
                                lastReconcileAt = snapshot.LastReconcileAt,
                                errors = snapshot.Errors
                            });
    }

    #endregion // Static methods
}