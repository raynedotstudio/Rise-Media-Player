using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rise.App.Player;

namespace Rise.Player.Core.Tests;

[TestClass]
public sealed class SeekScrubStateTests
{
    private static readonly DateTime Start = new(2024, 1, 1, 12, 0, 0);

    [TestMethod]
    public void ShouldLiveSeek_ReturnsFalse_WhenNotScrubbing()
    {
        var state = new SeekScrubState();

        Assert.IsFalse(state.ShouldLiveSeek(Start));
    }

    [TestMethod]
    public void ShouldLiveSeek_PassesFirstCallAfterBegin_AndThrottlesWithinInterval()
    {
        var state = new SeekScrubState(TimeSpan.FromMilliseconds(500));
        state.Begin();

        Assert.IsTrue(state.ShouldLiveSeek(Start));
        Assert.IsFalse(state.ShouldLiveSeek(Start.AddMilliseconds(499)));
        Assert.IsTrue(state.ShouldLiveSeek(Start.AddMilliseconds(500)));
    }

    [TestMethod]
    public void Begin_ResetsThrottle()
    {
        var state = new SeekScrubState(TimeSpan.FromMilliseconds(500));
        state.Begin();
        Assert.IsTrue(state.ShouldLiveSeek(Start));
        state.End();

        state.Begin();

        Assert.IsTrue(state.ShouldLiveSeek(Start.AddMilliseconds(10)));
    }

    [TestMethod]
    public void End_StopsScrubbing()
    {
        var state = new SeekScrubState();
        state.Begin();

        state.End();

        Assert.IsFalse(state.IsScrubbing);
        Assert.IsFalse(state.ShouldLiveSeek(Start));
    }

    [TestMethod]
    [DataRow(0.0, 200.0, 0.0)]
    [DataRow(50.0, 200.0, 0.25)]
    [DataRow(200.0, 200.0, 1.0)]
    [DataRow(-10.0, 200.0, 0.0)]
    [DataRow(400.0, 200.0, 1.0)]
    [DataRow(10.0, 0.0, 1.0)]
    public void RatioFromTrackPosition_ClampsToUnitRange(double position, double width, double expected)
    {
        Assert.AreEqual(expected, SeekScrubState.RatioFromTrackPosition(position, width), 1e-6);
    }

    [TestMethod]
    [DataRow(0.0, 100.0, 0.0)]
    [DataRow(25.0, 100.0, 0.25)]
    [DataRow(150.0, 100.0, 1.0)]
    [DataRow(-5.0, 100.0, 0.0)]
    [DataRow(10.0, 0.0, 0.0)]
    public void SliderRatio_ClampsToUnitRange(double value, double maximum, double expected)
    {
        Assert.AreEqual(expected, SeekScrubState.SliderRatio(value, maximum), 1e-6);
    }
}
