using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class ControlsLiftOffsetsTests
{
    [TestMethod]
    public void CompactCard_RevealedLiftsAboveControls()
    {
        Assert.AreEqual(-60.0, ControlsLiftOffsets.CompactCard(true, 50, 10));
    }

    [TestMethod]
    public void CompactCard_HiddenReturnsToZero()
    {
        Assert.AreEqual(0.0, ControlsLiftOffsets.CompactCard(false, 50, 10));
    }

    [TestMethod]
    public void MusicCard_RevealedLiftsByHalfSlider()
    {
        Assert.AreEqual(-16.0, ControlsLiftOffsets.MusicCard(true, 32));
    }

    [TestMethod]
    public void MusicCard_HiddenReturnsToZero()
    {
        Assert.AreEqual(0.0, ControlsLiftOffsets.MusicCard(false, 32));
    }

    [TestMethod]
    public void ShouldAnimate_FirstValueAlwaysAnimates()
    {
        Assert.IsTrue(ControlsLiftOffsets.ShouldAnimate(-10, double.NaN));
    }

    [TestMethod]
    public void ShouldAnimate_SmallChangeIsSkipped()
    {
        Assert.IsFalse(ControlsLiftOffsets.ShouldAnimate(-10.3, -10));
    }

    [TestMethod]
    public void ShouldAnimate_LargeChangeAnimates()
    {
        Assert.IsTrue(ControlsLiftOffsets.ShouldAnimate(-20, -10));
    }
}
