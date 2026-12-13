using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class VideoAspectRulesTests
{
    [TestMethod]
    public void Resolve_DividesWidthByHeight()
    {
        Assert.AreEqual(16.0 / 9.0, VideoAspectRules.Resolve(1920, 1080, 0, 0), 0.0001);
    }

    [TestMethod]
    [DataRow(90)]
    [DataRow(270)]
    public void Resolve_SwapsDimensionsForQuarterTurns(double rotation)
    {
        Assert.AreEqual(9.0 / 16.0, VideoAspectRules.Resolve(1920, 1080, rotation, 0), 0.0001);
    }

    [TestMethod]
    public void Resolve_KeepsDimensionsForOtherRotations()
    {
        Assert.AreEqual(16.0 / 9.0, VideoAspectRules.Resolve(1920, 1080, 180, 0), 0.0001);
    }

    [TestMethod]
    public void Resolve_FallsBackToReportedAspectWhenSizeUnknown()
    {
        Assert.AreEqual(1.5, VideoAspectRules.Resolve(0, 1080, 0, 1.5), 0.0001);
    }
}
