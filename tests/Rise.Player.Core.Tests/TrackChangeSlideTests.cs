using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class TrackChangeSlideTests
{
    [TestMethod]
    public void NoAnimationWithoutBothPaths()
    {
        Assert.IsFalse(TrackChangeSlide.ShouldAnimate(null, "b.mp3"));
        Assert.IsFalse(TrackChangeSlide.ShouldAnimate("a.mp3", null));
    }

    [TestMethod]
    public void NoAnimationForSamePathIgnoringCase()
    {
        Assert.IsFalse(TrackChangeSlide.ShouldAnimate("C:\\Music\\A.mp3", "c:\\music\\a.MP3"));
    }

    [TestMethod]
    public void AnimatesWhenPathChanges()
    {
        Assert.IsTrue(TrackChangeSlide.ShouldAnimate("a.mp3", "b.mp3"));
    }

    [TestMethod]
    public void TitleAlwaysSlidesAndUnchangedPartsStay()
    {
        var parts = TrackChangeSlide.Parts(sameArtwork: true, sameAlbum: false, sameArtist: true);

        Assert.IsTrue(parts.Title);
        Assert.IsFalse(parts.Artwork);
        Assert.IsTrue(parts.Album);
        Assert.IsFalse(parts.Artist);
    }

    [TestMethod]
    public void OffsetFollowsNavigationDirection()
    {
        Assert.AreEqual(28.0, TrackChangeSlide.Offset(1));
        Assert.AreEqual(28.0, TrackChangeSlide.Offset(0));
        Assert.AreEqual(-28.0, TrackChangeSlide.Offset(-1));
    }
}
