using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class PlayerArtworkSizingTests
{
    [TestMethod]
    public void LargeWindowCapsArtworkAt360()
    {
        var sizes = PlayerArtworkSizing.Calculate(3000, 3000);

        Assert.AreEqual(360, sizes.Artwork);
        Assert.AreEqual(128, sizes.CompactArtwork);
    }

    [TestMethod]
    public void SmallWindowFloorsArtworkAt112()
    {
        var sizes = PlayerArtworkSizing.Calculate(100, 100);

        Assert.AreEqual(112, sizes.Artwork);
        Assert.AreEqual(56, sizes.CompactArtwork);
    }

    [TestMethod]
    public void InfoWidthTracksWindowMinusArtwork()
    {
        var sizes = PlayerArtworkSizing.Calculate(1000, 800);

        Assert.AreEqual(556, sizes.InfoMaxWidth, 0.001);
    }

    [TestMethod]
    public void InfoWidthIsClampedToMaximumOnWideWindows()
    {
        var sizes = PlayerArtworkSizing.Calculate(3000, 800);

        Assert.AreEqual(560, sizes.InfoMaxWidth, 0.001);
    }

    [TestMethod]
    public void CompactCardHasMinimumWidthOf100()
    {
        var sizes = PlayerArtworkSizing.Calculate(50, 50);

        Assert.AreEqual(100, sizes.CompactCardMaxWidth);
    }
}
