using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class PlaybackModesTests
{
    [TestMethod]
    public void NextRepeat_OffGoesToAllWhenQueueHasMultipleTracks()
    {
        Assert.AreEqual(RepeatMode.All, PlaybackModes.NextRepeat(RepeatMode.Off, true));
    }

    [TestMethod]
    public void NextRepeat_OffGoesToOneForSingleTrack()
    {
        Assert.AreEqual(RepeatMode.One, PlaybackModes.NextRepeat(RepeatMode.Off, false));
    }

    [TestMethod]
    public void NextRepeat_AllGoesToOne()
    {
        Assert.AreEqual(RepeatMode.One, PlaybackModes.NextRepeat(RepeatMode.All, true));
    }

    [TestMethod]
    public void NextRepeat_OneGoesToOff()
    {
        Assert.AreEqual(RepeatMode.Off, PlaybackModes.NextRepeat(RepeatMode.One, true));
    }

    [TestMethod]
    public void ToggledFit_SwitchesBetweenFillAndFit()
    {
        Assert.AreEqual(VideoFitMode.Fill, PlaybackModes.ToggledFit(VideoFitMode.Fit));
        Assert.AreEqual(VideoFitMode.Fit, PlaybackModes.ToggledFit(VideoFitMode.Fill));
    }

    [TestMethod]
    public void ToggledFit_OtherModesGoToFill()
    {
        Assert.AreEqual(VideoFitMode.Fill, PlaybackModes.ToggledFit(VideoFitMode.Stretch));
    }
}
