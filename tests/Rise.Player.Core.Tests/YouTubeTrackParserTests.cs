using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class YouTubeTrackParserTests
{
    [TestMethod]
    public void Normalize_StripsTopicSuffixFromArtist()
    {
        var (title, artist) = YouTubeTrackParser.Normalize("Never Gonna Give You Up", "Rick Astley - Topic");

        Assert.AreEqual("Never Gonna Give You Up", title);
        Assert.AreEqual("Rick Astley", artist);
    }

    [TestMethod]
    public void Normalize_RemovesNoiseSuffixesAndMovesArtistPrefix()
    {
        var (title, artist) = YouTubeTrackParser.Normalize("Rick Astley - Never Gonna Give You Up (Official Video) (4K Remaster)", "Rick Astley");

        Assert.AreEqual("Never Gonna Give You Up", title);
        Assert.AreEqual("Rick Astley", artist);
    }

    [TestMethod]
    public void ParseOEmbed_ReadsTitleArtistAndThumbnail()
    {
        const string json = """{"title":"Never Gonna Give You Up","author_name":"Rick Astley - Topic","thumbnail_url":"https://i.ytimg.com/vi/x/hqdefault.jpg"}""";

        var parsed = YouTubeTrackParser.ParseOEmbed(json);

        Assert.AreEqual("Never Gonna Give You Up", parsed.Title);
        Assert.AreEqual("Rick Astley", parsed.Artist);
        Assert.AreEqual("https://i.ytimg.com/vi/x/hqdefault.jpg", parsed.ThumbnailUrl);
    }

    [TestMethod]
    public void ParseOEmbed_ReturnsEmptyForInvalidJson()
    {
        Assert.AreEqual("", YouTubeTrackParser.ParseOEmbed("not json").Title);
    }
}
