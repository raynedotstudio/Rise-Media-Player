using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class AppleMusicLinkParserTests
{
    [TestMethod]
    [DataRow("https://music.apple.com/us/album/alone-again/1499378108?i=1499378115", true)]
    [DataRow("https://MUSIC.APPLE.COM/us/album/x/1499378108", true)]
    [DataRow("https://music.apple.com.evil.example/us/album/x/1", false)]
    [DataRow("https://open.spotify.com/track/abc", false)]
    [DataRow("not a url", false)]
    public void IsAppleMusicUrl_MatchesOnlyAppleMusicHost(string url, bool expected)
    {
        Assert.AreEqual(expected, AppleMusicLinkParser.IsAppleMusicUrl(url));
    }

    [TestMethod]
    public void TryGetLookupId_PrefersTrackIdOverAlbumId()
    {
        var found = AppleMusicLinkParser.TryGetLookupId("https://music.apple.com/us/album/alone-again/1499378108?i=1499378115", out var id);

        Assert.IsTrue(found);
        Assert.AreEqual("1499378115", id);
    }

    [TestMethod]
    public void TryGetLookupId_UsesAlbumIdWhenNoTrackId()
    {
        var found = AppleMusicLinkParser.TryGetLookupId("https://music.apple.com/us/album/alone-again/1499378108", out var id);

        Assert.IsTrue(found);
        Assert.AreEqual("1499378108", id);
    }

    [TestMethod]
    public void TryGetLookupId_UsesArtistIdForArtistLinks()
    {
        var found = AppleMusicLinkParser.TryGetLookupId("https://music.apple.com/us/artist/rick-astley/82465", out var id);

        Assert.IsTrue(found);
        Assert.AreEqual("82465", id);
    }

    [TestMethod]
    public void TryGetLookupId_IgnoresNonNumericTrackId()
    {
        var found = AppleMusicLinkParser.TryGetLookupId("https://music.apple.com/us/album/alone-again/1499378108?i=abc", out var id);

        Assert.IsTrue(found);
        Assert.AreEqual("1499378108", id);
    }

    [TestMethod]
    public void TryGetLookupId_ReturnsFalseWhenNoNumericIdPresent()
    {
        var found = AppleMusicLinkParser.TryGetLookupId("https://music.apple.com/us/browse", out var id);

        Assert.IsFalse(found);
        Assert.AreEqual(string.Empty, id);
    }

    [TestMethod]
    public void ParseTracks_ReturnsOnlyTracksWithMetadata()
    {
        const string json = """
            {
              "resultCount": 3,
              "results": [
                { "wrapperType": "collection", "collectionId": 1499378108, "collectionName": "Album" },
                { "wrapperType": "track", "trackName": "One", "artistName": "Artist", "collectionName": "Album", "artworkUrl100": "https://a.example/100x100bb.jpg", "previewUrl": "https://a.example/one.m4a", "trackTimeMillis": 221373 },
                { "wrapperType": "track", "trackName": "Two", "artistName": "Artist" }
              ]
            }
            """;

        var tracks = AppleMusicLinkParser.ParseTracks(json);

        Assert.AreEqual(2, tracks.Count);
        Assert.AreEqual("One", tracks[0].Title);
        Assert.AreEqual("Artist", tracks[0].Artist);
        Assert.AreEqual("Album", tracks[0].Album);
        Assert.AreEqual("https://a.example/600x600bb.jpg", tracks[0].ArtworkUrl);
        Assert.AreEqual("https://a.example/one.m4a", tracks[0].PreviewUrl);
        Assert.AreEqual(TimeSpan.FromMilliseconds(221373), tracks[0].Duration);
        Assert.IsNull(tracks[1].PreviewUrl);
    }

    [TestMethod]
    public void ParseTracks_SkipsTracksWithoutTitleOrArtist()
    {
        const string json = """
            { "results": [ { "wrapperType": "track", "trackName": "No artist" } ] }
            """;

        Assert.AreEqual(0, AppleMusicLinkParser.ParseTracks(json).Count);
    }

    [TestMethod]
    public void ParseTracks_ReturnsEmptyWhenNoResults()
    {
        Assert.AreEqual(0, AppleMusicLinkParser.ParseTracks("{ \"resultCount\": 0 }").Count);
    }

    [TestMethod]
    public void BuildSearchQuery_CombinesArtistAndTitle()
    {
        var track = new MusicTrack("Alone Again", "Gilbert O'Sullivan", "Himself", null, null, TimeSpan.Zero);

        Assert.AreEqual("Gilbert O'Sullivan - Alone Again", AppleMusicLinkParser.BuildSearchQuery(track));
    }

    [TestMethod]
    public void IsSameSong_MatchesTitleAndArtistIgnoringCaseAndSpaces()
    {
        var track = new MusicTrack("Alone Again", "Gilbert O'Sullivan", "Himself", null, null, TimeSpan.Zero);

        Assert.IsTrue(AppleMusicLinkParser.IsSameSong(track, " alone again ", "GILBERT O'SULLIVAN"));
    }

    [TestMethod]
    public void IsSameSong_RejectsDifferentArtist()
    {
        var track = new MusicTrack("Alone Again", "Gilbert O'Sullivan", "Himself", null, null, TimeSpan.Zero);

        Assert.IsFalse(AppleMusicLinkParser.IsSameSong(track, "Alone Again", "Someone Else"));
    }
}
