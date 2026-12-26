using PlexToJellyfinSync.Core.Models;
using PlexToJellyfinSync.Service;

namespace PlexToJellyfinSync.Tests;

/// <summary>
/// Tests for <see cref="WatchAggregator"/>
/// </summary>
[TestClass]
public sealed class WatchAggregatorTests
{
    #region Methods

    /// <summary>
    /// When all children are watched the aggregate is watched
    /// </summary>
    [TestMethod]
    public void WatchAggregatorAllWatchedReturnsWatched()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = true,
                               PlayCount = 1,
                               LastPlayed = DateTimeOffset.UnixEpoch.AddDays(1)
                           },
                           new()
                           {
                               Watched = true,
                               PlayCount = 2,
                               LastPlayed = DateTimeOffset.UnixEpoch.AddDays(2)
                           }
                       };

        var result = WatchAggregator.Aggregate(children);

        Assert.IsTrue(result.Watched, "Aggregate should be watched!");
        Assert.AreEqual(DateTimeOffset.UnixEpoch.AddDays(2), result.LastPlayed, "Last played should be the maximum!");
    }

    /// <summary>
    /// When at least one child is unwatched the aggregate is not watched
    /// </summary>
    [TestMethod]
    public void WatchAggregatorPartiallyWatchedReturnsNotWatched()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = true
                           },
                           new()
                           {
                               Watched = false
                           }
                       };

        var result = WatchAggregator.Aggregate(children);

        Assert.IsFalse(result.Watched, "Aggregate should not be watched!");
    }

    /// <summary>
    /// A partially watched aggregate must not report a last played timestamp, since that would
    /// contradict the unwatched state
    /// </summary>
    [TestMethod]
    public void WatchAggregatorPartiallyWatchedReturnsNoLastPlayed()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = true,
                               PlayCount = 1,
                               LastPlayed = DateTimeOffset.UnixEpoch.AddDays(1)
                           },
                           new()
                           {
                               Watched = false
                           }
                       };

        var result = WatchAggregator.Aggregate(children);

        Assert.IsFalse(result.Watched, "Aggregate should not be watched!");
        Assert.IsNull(result.LastPlayed, "Partially watched aggregate should have no last played!");
    }

    /// <summary>
    /// A last played timestamp equal to <see cref="DateTimeOffset.MinValue"/> must not be
    /// mistaken for the absence of a value
    /// </summary>
    [TestMethod]
    public void WatchAggregatorAllWatchedWithMinValueLastPlayedReturnsMinValue()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = true,
                               PlayCount = 1,
                               LastPlayed = DateTimeOffset.MinValue
                           }
                       };

        var result = WatchAggregator.Aggregate(children);

        Assert.AreEqual(DateTimeOffset.MinValue, result.LastPlayed, "A genuine minimum-value last played should be preserved, not treated as absent!");
    }

    /// <summary>
    /// When all children are watched but only some carry a last played value, the maximum of the
    /// values that are present is used
    /// </summary>
    [TestMethod]
    public void WatchAggregatorAllWatchedWithMixedLastPlayedReturnsMaxOfPresentValues()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = true,
                               PlayCount = 1,
                               LastPlayed = null
                           },
                           new()
                           {
                               Watched = true,
                               PlayCount = 1,
                               LastPlayed = DateTimeOffset.UnixEpoch.AddDays(1)
                           }
                       };

        var result = WatchAggregator.Aggregate(children);

        Assert.AreEqual(DateTimeOffset.UnixEpoch.AddDays(1), result.LastPlayed, "The last played value that is present should be used!");
    }

    /// <summary>
    /// When all children are watched but none carries a last played value, the aggregate has none
    /// either
    /// </summary>
    [TestMethod]
    public void WatchAggregatorAllWatchedWithoutLastPlayedReturnsNull()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = true,
                               PlayCount = 1,
                               LastPlayed = null
                           }
                       };

        var result = WatchAggregator.Aggregate(children);

        Assert.IsNull(result.LastPlayed, "An aggregate with no last played value among its children should have none either!");
    }

    /// <summary>
    /// An empty collection yields an unwatched aggregate
    /// </summary>
    [TestMethod]
    public void WatchAggregatorNoChildrenReturnsDefault()
    {
        var result = WatchAggregator.Aggregate([]);

        Assert.IsFalse(result.Watched, "Empty aggregate should not be watched!");
        Assert.IsNull(result.LastPlayed, "Empty aggregate should have no last played!");
    }

    /// <summary>
    /// A sequence of watched children is read in a single pass
    /// </summary>
    [TestMethod]
    [TestCategory("AC2")]
    public void WatchAggregatorAllWatchedSequenceIsReadOnce()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = true,
                               PlayCount = 2,
                               LastPlayed = DateTimeOffset.UnixEpoch.AddDays(1)
                           },
                           new()
                           {
                               Watched = true,
                               PlayCount = 3,
                               LastPlayed = DateTimeOffset.UnixEpoch.AddDays(2)
                           }
                       };
        var readStarts = new List<int>();
        var handedOut = new List<WatchInfo>();

        WatchAggregator.Aggregate(ReadRecorded(children, readStarts, handedOut));

        Assert.HasCount(1, readStarts, "The sequence should be read only once, since each read repeats the projection!");
        Assert.AreSequenceEqual(children, handedOut, "Every watched child should be handed out exactly once!");
    }

    /// <summary>
    /// Reading a partially watched sequence ends at the first unwatched child
    /// </summary>
    [TestMethod]
    [TestCategory("AC2")]
    public void WatchAggregatorPartiallyWatchedSequenceStopsAtFirstUnwatched()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = true
                           },
                           new()
                           {
                               Watched = false
                           },
                           new()
                           {
                               Watched = true
                           }
                       };
        var readStarts = new List<int>();
        var handedOut = new List<WatchInfo>();

        WatchAggregator.Aggregate(ReadRecorded(children, readStarts, handedOut));

        Assert.HasCount(1, readStarts, "The sequence should be read only once, since each read repeats the projection!");
        Assert.AreSequenceEqual(children.GetRange(0, 2), handedOut, "Nothing after the first unwatched child should be read!");
    }

    /// <summary>
    /// Reading a sequence of unwatched children ends at the first child
    /// </summary>
    [TestMethod]
    [TestCategory("AC2")]
    public void WatchAggregatorUnwatchedSequenceStopsAtFirstChild()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = false
                           },
                           new()
                           {
                               Watched = false
                           }
                       };
        var readStarts = new List<int>();
        var handedOut = new List<WatchInfo>();

        WatchAggregator.Aggregate(ReadRecorded(children, readStarts, handedOut));

        Assert.HasCount(1, readStarts, "The sequence should be read only once, since each read repeats the projection!");
        Assert.AreSequenceEqual(children.GetRange(0, 1), handedOut, "Nothing after the first unwatched child should be read!");
    }

    /// <summary>
    /// An empty sequence is read in a single pass
    /// </summary>
    [TestMethod]
    [TestCategory("AC2")]
    public void WatchAggregatorEmptySequenceIsReadOnce()
    {
        var readStarts = new List<int>();
        var handedOut = new List<WatchInfo>();

        WatchAggregator.Aggregate(ReadRecorded([], readStarts, handedOut));

        Assert.HasCount(1, readStarts, "The sequence should be read only once, since each read repeats the projection!");
        Assert.IsEmpty(handedOut, "An empty sequence has no child to hand out!");
    }

    /// <summary>
    /// A sequence of watched children yields a watched aggregate with play count one and the newest time present
    /// </summary>
    [TestMethod]
    [TestCategory("AC1")]
    public void WatchAggregatorAllWatchedSequenceReturnsPlayCountOneAndNewestLastPlayed()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = true,
                               PlayCount = 2,
                               LastPlayed = DateTimeOffset.UnixEpoch.AddDays(1)
                           },
                           new()
                           {
                               Watched = true,
                               PlayCount = 3,
                               LastPlayed = DateTimeOffset.UnixEpoch.AddDays(3)
                           },
                           new()
                           {
                               Watched = true,
                               PlayCount = 2,
                               LastPlayed = null
                           },
                           new()
                           {
                               Watched = true,
                               PlayCount = 3,
                               LastPlayed = DateTimeOffset.UnixEpoch.AddDays(2)
                           }
                       };

        var result = WatchAggregator.Aggregate(ReadRecorded(children, [], []));

        Assert.IsTrue(result.Watched, "An aggregate of watched children should be watched!");
        Assert.AreEqual(1, result.PlayCount, "A watched aggregate counts as played once, not as the sum or maximum of its children!");
        Assert.AreEqual(DateTimeOffset.UnixEpoch.AddDays(3), result.LastPlayed, "The newest time present should be used, not the last one read!");
    }

    /// <summary>
    /// A partially watched sequence yields the unwatched state
    /// </summary>
    [TestMethod]
    [TestCategory("AC1")]
    public void WatchAggregatorPartiallyWatchedSequenceReturnsUnwatchedState()
    {
        var children = new List<WatchInfo>
                       {
                           new()
                           {
                               Watched = true,
                               PlayCount = 2,
                               LastPlayed = DateTimeOffset.UnixEpoch.AddDays(1)
                           },
                           new()
                           {
                               Watched = false
                           }
                       };

        var result = WatchAggregator.Aggregate(ReadRecorded(children, [], []));

        Assert.IsFalse(result.Watched, "A partially watched aggregate should not be watched!");
        Assert.AreEqual(0, result.PlayCount, "A partially watched aggregate should not count as played!");
        Assert.IsNull(result.LastPlayed, "A partially watched aggregate should have no last played!");
    }

    /// <summary>
    /// An empty sequence yields the unwatched state
    /// </summary>
    [TestMethod]
    [TestCategory("AC1")]
    public void WatchAggregatorEmptySequenceReturnsUnwatchedState()
    {
        var result = WatchAggregator.Aggregate(ReadRecorded([], [], []));

        Assert.IsFalse(result.Watched, "Empty aggregate should not be watched!");
        Assert.AreEqual(0, result.PlayCount, "Empty aggregate should not count as played!");
        Assert.IsNull(result.LastPlayed, "Empty aggregate should have no last played!");
    }

    /// <summary>
    /// Yields the children as a sequence which is not a collection and records how it is read
    /// </summary>
    /// <param name="children">Watch states to yield</param>
    /// <param name="readStarts">Receives one entry for every read that starts</param>
    /// <param name="handedOut">Receives every child handed out to the reader</param>
    /// <returns>The recording sequence</returns>
    private static IEnumerable<WatchInfo> ReadRecorded(List<WatchInfo> children, List<int> readStarts, List<WatchInfo> handedOut)
    {
        readStarts.Add(readStarts.Count);

        foreach (var child in children)
        {
            handedOut.Add(child);

            yield return child;
        }
    }

    #endregion // Methods
}