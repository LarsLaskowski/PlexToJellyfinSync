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
        // Skeleton: removed with the implementation
#pragma warning disable S1172, RH2003
        throw new NotImplementedException();
#pragma warning restore S1172, RH2003
    }

    #endregion // Static methods
}