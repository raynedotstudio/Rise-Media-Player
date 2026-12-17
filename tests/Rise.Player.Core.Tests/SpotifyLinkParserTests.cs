using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class SpotifyLinkParserTests
{
    [TestMethod]
    [DataRow("https://open.spotify.com/track/4cOdK2wGLETKBW3PvgPWqT", SpotifyLinkKind.Track, "4cOdK2wGLETKBW3PvgPWqT")]
    [DataRow("https://open.spotify.com/intl-de/album/6eUW0wxWtzkFdaEFsTJto6?si=abc", SpotifyLinkKind.Album, "6eUW0wxWtzkFdaEFsTJto6")]
    [DataRow("https://open.spotify.com/embed/playlist/37i9dQZF1DXcBWIGoYBM5M", SpotifyLinkKind.Playlist, "37i9dQZF1DXcBWIGoYBM5M")]
    [DataRow("https://open.spotify.com/artist/0gxyHStUsqpMadRV0Di1Qt", SpotifyLinkKind.Artist, "0gxyHStUsqpMadRV0Di1Qt")]
    public void TryParseUrl_ReadsKindAndId(string url, SpotifyLinkKind kind, string id)
    {
        Assert.IsTrue(SpotifyLinkParser.TryParseUrl(url, out var link));
        Assert.AreEqual(kind, link.Kind);
        Assert.AreEqual(id, link.Id);
    }

    [TestMethod]
    [DataRow("https://open.spotify.com.evil.example/track/abc")]
    [DataRow("https://music.apple.com/us/album/x/1")]
    [DataRow("https://open.spotify.com/show/abc")]
    [DataRow("not a url")]
    public void TryParseUrl_RejectsUnsupportedLinks(string url)
    {
        Assert.IsFalse(SpotifyLinkParser.TryParseUrl(url, out _));
    }

    [TestMethod]
    public void ParseEmbedHtml_ReadsAlbumTrackListAndArtwork()
    {
        const string html = """
            <html><body><script id="__NEXT_DATA__" type="application/json">{"props":{"pageProps":{"state":{"data":{"entity":{"type":"album","name":"Whenever You Need Somebody","subtitle":"Rick Astley","visualIdentity":{"image":[{"url":"https://image-cdn.example/64.jpg","maxWidth":64},{"url":"https://image-cdn.example/640.jpg","maxWidth":640}]},"trackList":[{"title":"Never Gonna Give You Up","subtitle":"Rick Astley","duration":213573,"audioPreview":{"url":"https://p.scdn.co/preview1"}},{"title":"Together Forever","subtitle":"Rick Astley","duration":205533}]}}}}}}</script></body></html>
            """;

        var tracks = SpotifyLinkParser.ParseEmbedHtml(html);

        Assert.AreEqual(2, tracks.Count);
        Assert.AreEqual("Never Gonna Give You Up", tracks[0].Title);
        Assert.AreEqual("Rick Astley", tracks[0].Artist);
        Assert.AreEqual("Whenever You Need Somebody", tracks[0].Album);
        Assert.AreEqual("https://image-cdn.example/640.jpg", tracks[0].ArtworkUrl);
        Assert.AreEqual("https://p.scdn.co/preview1", tracks[0].PreviewUrl);
        Assert.AreEqual(TimeSpan.FromMilliseconds(213573), tracks[0].Duration);
    }

    [TestMethod]
    public void ParseEntityJson_ReadsSingleTrack()
    {
        const string json = """
            {"props":{"pageProps":{"state":{"data":{"entity":{"type":"track","name":"Never Gonna Give You Up","artists":[{"name":"Rick Astley"}],"duration":213560,"audioPreview":{"url":"https://p.scdn.co/preview"}}}}}}}
            """;

        var tracks = SpotifyLinkParser.ParseEntityJson(json);

        Assert.AreEqual(1, tracks.Count);
        Assert.AreEqual("Rick Astley", tracks[0].Artist);
        Assert.AreEqual("https://p.scdn.co/preview", tracks[0].PreviewUrl);
    }

    [TestMethod]
    public void ParseEntityJson_ReadsAllTracksFromArtistEmbed()
    {
        const string json = """
            {"props":{"pageProps":{"state":{"data":{"entity":{"type":"artist","name":"Rick Astley","trackList":[{"title":"Never Gonna Give You Up","subtitle":"Rick Astley","duration":213573},{"title":"Together Forever","subtitle":"Rick Astley","duration":205533},{"title":"Whenever You Need Somebody","subtitle":"Rick Astley","duration":192000}]}}}}}}
            """;

        var tracks = SpotifyLinkParser.ParseEntityJson(json);

        Assert.AreEqual(3, tracks.Count);
        Assert.AreEqual("Together Forever", tracks[1].Title);
        Assert.AreEqual("Rick Astley", tracks[2].Artist);
        Assert.AreEqual(string.Empty, tracks[0].Album);
    }

    [TestMethod]
    public void ParseEmbedHtml_ReturnsEmptyForMissingOrInvalidData()
    {
        Assert.AreEqual(0, SpotifyLinkParser.ParseEmbedHtml("<html></html>").Count);
        Assert.AreEqual(0, SpotifyLinkParser.ParseEntityJson("not json").Count);
    }
}
