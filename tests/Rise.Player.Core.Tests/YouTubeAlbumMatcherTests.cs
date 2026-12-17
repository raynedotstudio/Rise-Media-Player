using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class YouTubeAlbumMatcherTests
{
    [TestMethod]
    public void AlbumName_ReturnsTitleWithoutPrefix()
    {
        Assert.AreEqual("Himself Plays Gilbert O'Sullivan", YouTubeAlbumMatcher.AlbumName("Album - Himself Plays Gilbert O'Sullivan"));
    }

    [TestMethod]
    public void AlbumName_ReturnsNullForNonAlbum()
    {
        Assert.IsNull(YouTubeAlbumMatcher.AlbumName("Gilbert O'Sullivan - Alone Again"));
    }

    [TestMethod]
    [DataRow("Southpaw", "Southpaw (Deluxe Edition)", true)]
    [DataRow("Himself", "himself", true)]
    [DataRow("Himself", "Himself Plays Gilbert O'Sullivan", false)]
    [DataRow("Himself", "Southpaw", false)]
    public void IsSameAlbum_IgnoresCaseAndEditionSuffix(string apple, string youTube, bool expected)
    {
        Assert.AreEqual(expected, YouTubeAlbumMatcher.IsSameAlbum(apple, youTube));
    }

    [TestMethod]
    public void FindTrackId_MatchesTitleIgnoringPunctuationAndCase()
    {
        var tracks = new[] { ("a", "Doing The Best I Can"), ("b", "Alone Again (Naturally)"), ("c", "Matrimony") };

        Assert.AreEqual("b", YouTubeAlbumMatcher.FindTrackId("Alone Again Naturally", tracks));
    }

    [TestMethod]
    public void FindTrackId_ReturnsNullWhenAlbumHasNoSuchTrack()
    {
        var tracks = new[] { ("a", "Matrimony") };

        Assert.IsNull(YouTubeAlbumMatcher.FindTrackId("Alone Again", tracks));
    }
}
