using PlexToJellyfinSync.Core.Models;

namespace PlexToJellyfinSync.Service;

/// <summary>
/// Aggregates episode watch states into season and series watch states
/// </summary>
public static class WatchAggregator
{
    #region Methods

    /// <summary>
    /// Aggregate the watch states of child items
    /// </summary>
    /// <param name="children">Child watch states (for example episodes of a season); the sequence is read once and only up to the first unwatched child</param>
    /// <returns>Aggregated watch state</returns>
    public static WatchInfo Aggregate(IEnumerable<WatchInfo> children)
    {
        var hasChildren = false;
        DateTimeOffset? lastPlayed = null;

        foreach (var child in children)
        {
            if (child.Watched == false)
            {
                return new WatchInfo();
            }

            hasChildren = true;

            if (lastPlayed is null || child.LastPlayed > lastPlayed)
            {
                lastPlayed = child.LastPlayed;
            }
        }

        return new WatchInfo
               {
                   Watched = hasChildren,
                   PlayCount = hasChildren ? 1 : 0,
                   LastPlayed = lastPlayed
               };
    }

    #endregion // Methods
}