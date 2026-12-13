using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class SphericalDragTests
{
    [TestMethod]
    public void HorizontalDragToRightYawsLeft()
    {
        var (yaw, pitch) = SphericalDrag.Delta(90, 100, 50, 200, 50, 1000, 500);

        Assert.AreEqual(-9.0, yaw, 1e-9);
        Assert.AreEqual(0.0, pitch, 1e-9);
    }

    [TestMethod]
    public void VerticalDragScalesByHeight()
    {
        var (yaw, pitch) = SphericalDrag.Delta(90, 0, 0, 0, 50, 1000, 500);

        Assert.AreEqual(0.0, yaw, 1e-9);
        Assert.AreEqual(9.0, pitch, 1e-9);
    }

    [TestMethod]
    public void ZeroSizedSurfaceDoesNotDivideByZero()
    {
        var (yaw, pitch) = SphericalDrag.Delta(90, 0, 0, 10, 10, 0, 0);

        Assert.AreEqual(-900.0, yaw, 1e-9);
        Assert.AreEqual(900.0, pitch, 1e-9);
    }
}
