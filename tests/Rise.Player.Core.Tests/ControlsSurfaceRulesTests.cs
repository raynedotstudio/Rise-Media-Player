using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class ControlsSurfaceRulesTests
{
    [TestMethod]
    public void Decide_RevealedFromHidden_Reveals()
    {
        Assert.AreEqual(ControlsSurfaceAction.Reveal,
            ControlsSurfaceRules.Decide(hasMedia: true, reveal: true, surfaceVisible: false, hiding: false));
    }

    [TestMethod]
    public void Decide_RevealedWhileShown_Keeps()
    {
        Assert.AreEqual(ControlsSurfaceAction.Keep,
            ControlsSurfaceRules.Decide(hasMedia: true, reveal: true, surfaceVisible: true, hiding: false));
    }

    [TestMethod]
    public void Decide_RevealedWhileHiding_RevealsAgain()
    {
        Assert.AreEqual(ControlsSurfaceAction.Reveal,
            ControlsSurfaceRules.Decide(hasMedia: true, reveal: true, surfaceVisible: true, hiding: true));
    }

    [TestMethod]
    public void Decide_NotRevealedWhileShown_Hides()
    {
        Assert.AreEqual(ControlsSurfaceAction.Hide,
            ControlsSurfaceRules.Decide(hasMedia: true, reveal: false, surfaceVisible: true, hiding: false));
    }

    [TestMethod]
    public void Decide_NotRevealedWhileAlreadyHiding_DoesNothing()
    {
        Assert.AreEqual(ControlsSurfaceAction.None,
            ControlsSurfaceRules.Decide(hasMedia: true, reveal: false, surfaceVisible: true, hiding: true));
    }

    [TestMethod]
    public void Decide_NotRevealedAndHidden_Collapses()
    {
        Assert.AreEqual(ControlsSurfaceAction.Collapse,
            ControlsSurfaceRules.Decide(hasMedia: true, reveal: false, surfaceVisible: false, hiding: false));
    }

    [TestMethod]
    public void Decide_NoMedia_CollapsesEvenWhenShown()
    {
        Assert.AreEqual(ControlsSurfaceAction.Collapse,
            ControlsSurfaceRules.Decide(hasMedia: false, reveal: true, surfaceVisible: true, hiding: false));
    }
}
