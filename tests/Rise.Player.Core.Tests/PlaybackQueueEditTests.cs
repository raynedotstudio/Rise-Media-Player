using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class PlaybackQueueEditTests
{
    private static PlaybackQueue Queue(int count, int index = 0)
    {
        var queue = new PlaybackQueue(new Random(7));
        queue.Replace(Enumerable.Range(0, count).Select(i => $"track{i}").ToList(), index);
        return queue;
    }

    [TestMethod]
    public void RemoveAt_BeforeCurrent_KeepsCurrentTrackAndReturnsFalse()
    {
        var queue = Queue(4, index: 2);

        var removedCurrent = queue.RemoveAt(0);

        Assert.IsFalse(removedCurrent);
        Assert.AreEqual(1, queue.Index);
        Assert.AreEqual("track2", queue.Current);
    }

    [TestMethod]
    public void RemoveAt_AfterCurrent_LeavesIndexAndReturnsFalse()
    {
        var queue = Queue(4, index: 1);

        var removedCurrent = queue.RemoveAt(3);

        Assert.IsFalse(removedCurrent);
        Assert.AreEqual(1, queue.Index);
        Assert.AreEqual("track1", queue.Current);
    }

    [TestMethod]
    public void RemoveAt_Current_ReturnsTrueAndPointsAtReplacement()
    {
        var queue = Queue(3, index: 1);

        var removedCurrent = queue.RemoveAt(1);

        Assert.IsTrue(removedCurrent);
        Assert.AreEqual(1, queue.Index);
        Assert.AreEqual("track2", queue.Current);
    }

    [TestMethod]
    public void RemoveAt_LastCurrent_ClampsIndexToNewEnd()
    {
        var queue = Queue(3, index: 2);

        var removedCurrent = queue.RemoveAt(2);

        Assert.IsTrue(removedCurrent);
        Assert.AreEqual(1, queue.Index);
        Assert.AreEqual("track1", queue.Current);
    }

    [TestMethod]
    public void Swap_CurrentTrackMovesWithIndex()
    {
        var queue = Queue(3, index: 0);

        queue.Swap(0, 1);

        Assert.AreEqual(1, queue.Index);
        Assert.AreEqual("track0", queue.Current);
        CollectionAssert.AreEqual(new[] { "track1", "track0", "track2" }, queue.Files.ToList());
    }

    [TestMethod]
    public void Swap_OtherTracks_LeaveIndexAlone()
    {
        var queue = Queue(4, index: 0);

        queue.Swap(2, 3);

        Assert.AreEqual(0, queue.Index);
        Assert.AreEqual("track0", queue.Current);
    }

    [TestMethod]
    public void NextIndex_InListOrder_ReturnsFollowingTrack()
    {
        var queue = Queue(3, index: 0);

        Assert.AreEqual(1, queue.NextIndex(repeatAll: false, shuffling: false));
    }

    [TestMethod]
    public void NextIndex_AtEndWithoutRepeat_ReturnsMinusOne()
    {
        var queue = Queue(3, index: 2);

        Assert.AreEqual(-1, queue.NextIndex(repeatAll: false, shuffling: false));
    }

    [TestMethod]
    public void NextIndex_AtEndWithRepeatAll_WrapsToStart()
    {
        var queue = Queue(3, index: 2);

        Assert.AreEqual(0, queue.NextIndex(repeatAll: true, shuffling: false));
    }

    [TestMethod]
    public void NextIndex_MatchesStepNext_WhileShuffling()
    {
        var queue = Queue(5, index: 0);
        queue.RebuildShuffle(0);
        var predicted = queue.NextIndex(repeatAll: false, shuffling: true);

        queue.StepNext(repeatAll: false, shuffling: true);

        Assert.AreEqual(predicted, queue.Index);
    }

    [TestMethod]
    public void NextIndex_EndOfShuffleWithoutRepeat_ReturnsMinusOne()
    {
        var queue = Queue(3, index: 0);
        queue.RebuildShuffle(0);
        queue.ShufflePosition = queue.ShuffleCount - 1;

        Assert.AreEqual(-1, queue.NextIndex(repeatAll: true, shuffling: true));
    }

    [TestMethod]
    public void RefreshShuffleAfterChange_SingleTrack_ClearsShuffleAndReturnsFalse()
    {
        var queue = Queue(1);

        var shuffling = queue.RefreshShuffleAfterChange(shuffling: true);

        Assert.IsFalse(shuffling);
        Assert.AreEqual(0, queue.ShuffleCount);
    }

    [TestMethod]
    public void RefreshShuffleAfterChange_Shuffling_RebuildsAroundCurrentAndReturnsTrue()
    {
        var queue = Queue(4, index: 2);

        var shuffling = queue.RefreshShuffleAfterChange(shuffling: true);

        Assert.IsTrue(shuffling);
        Assert.AreEqual(4, queue.ShuffleCount);
        Assert.AreEqual(2, queue.ShuffledIndexAt(0));
    }

    [TestMethod]
    public void RefreshShuffleAfterChange_NotShuffling_LeavesShuffleOrderAlone()
    {
        var queue = Queue(4, index: 2);

        var shuffling = queue.RefreshShuffleAfterChange(shuffling: false);

        Assert.IsFalse(shuffling);
        Assert.AreEqual(0, queue.ShuffleCount);
    }
}
