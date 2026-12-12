using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rise.App.Player;

namespace Rise.Player.Core.Tests;

[TestClass]
public sealed class SphericalViewTests
{
    [TestMethod]
    public void LookWrapsYawIntoRange()
    {
        var view = SphericalView.Default.Look(190, 0);
        Assert.AreEqual(-170, view.Yaw, 1e-9);
        Assert.AreEqual(170, SphericalView.Default.Look(-190, 0).Yaw, 1e-9);
    }

    [TestMethod]
    public void LookClampsPitchShortOfThePole()
    {
        Assert.IsTrue(SphericalView.Default.Look(0, 500).Pitch < 90);
        Assert.IsTrue(SphericalView.Default.Look(0, -500).Pitch > -90);
    }

    [TestMethod]
    public void ZoomClampsFieldOfView()
    {
        Assert.AreEqual(SphericalView.MinFov, SphericalView.Default.Zoom(-1000).Fov, 1e-9);
        Assert.AreEqual(SphericalView.MaxFov, SphericalView.Default.Zoom(1000).Fov, 1e-9);
    }

    [TestMethod]
    public void ShaderOptionsUseRadians()
    {
        var options = SphericalView.Default.ToMpvShaderOptions();
        StringAssert.Contains(options, "mpv360/fov=1.570796");
        StringAssert.Contains(options, "mpv360/yaw=0.000000");
        StringAssert.Contains(options, "mpv360/input_projection=0");
    }
}
