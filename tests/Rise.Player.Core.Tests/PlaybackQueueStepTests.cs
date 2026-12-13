using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class PlaybackQueueStepTests
{
    private static PlaybackQueue CreateQueue(int count, int index = 0)
    {
        var queue = new PlaybackQueue(new Random(1));
        queue.Replace(Enumerable.Range(0, count).Select(i => $"track{i}.mp3").ToList(), index);
        return queue;
    }

    [TestMethod]
    public void NextAdvancesInListOrder()
    {
        var queue = CreateQueue(3);

        Assert.IsTrue(queue.StepNext(repeatAll: false, shuffling: false));
        Assert.AreEqual(1, queue.Index);
    }

    [TestMethod]
    public void NextStopsAtEndWithoutRepeat()
    {
        var queue = CreateQueue(3, index: 2);

        Assert.IsFalse(queue.CanStepNext(repeatAll: false, shuffling: false));
        Assert.IsFalse(queue.StepNext(repeatAll: false, shuffling: false));
        Assert.AreEqual(2, queue.Index);
    }

    [TestMethod]
    public void NextWrapsToStartWithRepeatAll()
    {
        var queue = CreateQueue(3, index: 2);

        Assert.IsTrue(queue.StepNext(repeatAll: true, shuffling: false));
        Assert.AreEqual(0, queue.Index);
    }

    [TestMethod]
    public void PreviousWrapsToEndWithRepeatAll()
    {
        var queue = CreateQueue(3, index: 0);

        Assert.IsTrue(queue.StepPrevious(repeatAll: true, shuffling: false));
        Assert.AreEqual(2, queue.Index);
    }

    [TestMethod]
    public void PreviousStopsAtStartWithoutRepeat()
    {
        var queue = CreateQueue(3, index: 0);

        Assert.IsFalse(queue.CanStepPrevious(repeatAll: false, shuffling: false));
        Assert.IsFalse(queue.StepPrevious(repeatAll: false, shuffling: false));
        Assert.AreEqual(0, queue.Index);
    }

    [TestMethod]
    public void SingleTrackCannotStep()
    {
        var queue = CreateQueue(1);

        Assert.IsFalse(queue.CanStepNext(repeatAll: true, shuffling: false));
        Assert.IsFalse(queue.CanStepPrevious(repeatAll: true, shuffling: false));
    }

    [TestMethod]
    public void ShuffledNextFollowsShuffleOrder()
    {
        var queue = CreateQueue(4);
        queue.RebuildShuffle(2);
        var second = queue.ShuffledIndexAt(1);

        Assert.IsTrue(queue.StepNext(repeatAll: false, shuffling: true));
        Assert.AreEqual(second, queue.Index);
        Assert.AreEqual(1, queue.ShufflePosition);
    }

    [TestMethod]
    public void ShuffledEndWithRepeatAllReshufflesAndRestarts()
    {
        var queue = CreateQueue(3);
        queue.RebuildShuffle(0);
        queue.ShufflePosition = queue.ShuffleCount - 1;

        Assert.IsTrue(queue.StepNext(repeatAll: true, shuffling: true));
        Assert.AreEqual(0, queue.ShufflePosition);
        Assert.AreEqual(queue.ShuffledIndexAt(0), queue.Index);
    }

    [TestMethod]
    public void ShuffledEndWithoutRepeatStops()
    {
        var queue = CreateQueue(3);
        queue.RebuildShuffle(0);
        queue.ShufflePosition = queue.ShuffleCount - 1;

        Assert.IsFalse(queue.CanStepNext(repeatAll: false, shuffling: true));
    }
}
