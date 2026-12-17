using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class YouTubeMatchScorerTests
{
    private static readonly AppleMusicTrack Studio = new("Alone Again", "Gilbert O'Sullivan", "Himself", null, null, TimeSpan.FromSeconds(217));

    [TestMethod]
    public void PickBest_PrefersStudioVersionOverLiveAndCover()
    {
        var candidates = new[]
        {
            new YouTubeCandidate("live", "Gilbert O'Sullivan - Alone Again (Live 1972)", TimeSpan.FromSeconds(260)),
            new YouTubeCandidate("cover", "Alone Again (cover)", TimeSpan.FromSeconds(217)),
            new YouTubeCandidate("studio", "Gilbert O'Sullivan - Alone Again", TimeSpan.FromSeconds(217)),
        };

        Assert.AreEqual("studio", YouTubeMatchScorer.PickBest(Studio, candidates));
    }

    [TestMethod]
    public void PickBest_UsesExactAppleDurationToPickStudioUpload()
    {
        var apple = new AppleMusicTrack("Alone Again (Naturally)", "Gilbert O'Sullivan", "Back to Front", null, null, TimeSpan.FromMilliseconds(221373));
        var candidates = new[]
        {
            new YouTubeCandidate("mix", "Alone Again (Original Mix)", TimeSpan.FromSeconds(228)),
            new YouTubeCandidate("studio", "Gilbert O'Sullivan - Alone Again (Naturally)", TimeSpan.FromSeconds(222)),
            new YouTubeCandidate("live", "Gilbert O'Sullivan - Alone Again (Naturally) (Live 1972)", TimeSpan.FromSeconds(250)),
        };

        Assert.AreEqual("studio", YouTubeMatchScorer.PickBest(apple, candidates));
    }

    [TestMethod]
    public void PickBest_RejectsVariantWhenTitleDoesNotAskForIt()
    {
        var candidates = new[] { new YouTubeCandidate("remix", "Alone Again (Remix)", TimeSpan.FromSeconds(217)) };

        Assert.IsNull(YouTubeMatchScorer.PickBest(Studio, candidates));
    }

    [TestMethod]
    public void PickBest_AllowsVariantWhenAppleTitleNamesIt()
    {
        var live = new AppleMusicTrack("Alone Again (Live)", "Gilbert O'Sullivan", "Live", null, null, TimeSpan.FromSeconds(260));
        var candidates = new[] { new YouTubeCandidate("live", "Alone Again (Live)", TimeSpan.FromSeconds(260)) };

        Assert.AreEqual("live", YouTubeMatchScorer.PickBest(live, candidates));
    }

    [TestMethod]
    public void PickBest_RejectsDurationFarFromTrack()
    {
        var candidates = new[] { new YouTubeCandidate("long", "Gilbert O'Sullivan - Alone Again", TimeSpan.FromSeconds(400)) };

        Assert.IsNull(YouTubeMatchScorer.PickBest(Studio, candidates));
    }

    [TestMethod]
    public void PickBest_RejectsTitleThatDoesNotContainTrackName()
    {
        var candidates = new[] { new YouTubeCandidate("other", "Gilbert O'Sullivan - Clair", TimeSpan.FromSeconds(217)) };

        Assert.IsNull(YouTubeMatchScorer.PickBest(Studio, candidates));
    }

    [TestMethod]
    public void PickBest_IgnoresDurationWhenUnknown()
    {
        var candidates = new[] { new YouTubeCandidate("unknown", "Gilbert O'Sullivan - Alone Again", TimeSpan.Zero) };

        Assert.AreEqual("unknown", YouTubeMatchScorer.PickBest(Studio, candidates));
    }
}
