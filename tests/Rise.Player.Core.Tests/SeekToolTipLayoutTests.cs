using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class SeekToolTipLayoutTests
{
    [TestMethod]
    public void CentresTipAboveSliderPointer()
    {
        var position = SeekToolTipLayout.Place(100, 500, 200, 60, 20, 1000);

        Assert.AreEqual(270, position.Left, 1e-9);
        Assert.AreEqual(474, position.Top, 1e-9);
    }

    [TestMethod]
    public void ClampsToLeftEdge()
    {
        var position = SeekToolTipLayout.Place(0, 500, 0, 60, 20, 1000);

        Assert.AreEqual(8, position.Left, 1e-9);
    }

    [TestMethod]
    public void ClampsToRightEdge()
    {
        var position = SeekToolTipLayout.Place(0, 500, 1000, 60, 20, 1000);

        Assert.AreEqual(932, position.Left, 1e-9);
    }

    [TestMethod]
    public void StaysBelowTopMarginWhenSliderIsNearTop()
    {
        var position = SeekToolTipLayout.Place(0, 10, 0, 60, 20, 1000);

        Assert.AreEqual(8, position.Top, 1e-9);
    }
}
