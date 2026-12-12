using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rise.Library;

namespace Rise.Library.Tests;

[TestClass]
public sealed class LibraryHubRulesTests
{
    [TestMethod]
    [DataRow(".mp4")]
    [DataRow(".MKV")]
    [DataRow(".webm")]
    public void IsVideo_ReturnsTrue_ForVideoExtensions(string extension)
    {
        Assert.IsTrue(LibraryHubRules.IsVideo(Item(extension)));
    }

    [TestMethod]
    [DataRow(".mp3")]
    [DataRow(".flac")]
    [DataRow("")]
    public void IsVideo_ReturnsFalse_ForNonVideoExtensions(string extension)
    {
        Assert.IsFalse(LibraryHubRules.IsVideo(Item(extension)));
    }

    [TestMethod]
    public void RuntimeLabel_UsesMinutes_UnderOneHour()
    {
        Assert.AreEqual("4 min", LibraryHubRules.RuntimeLabel(TimeSpan.FromSeconds(245)));
    }

    [TestMethod]
    public void RuntimeLabel_UsesHoursAndMinutes_OverOneHour()
    {
        Assert.AreEqual("1 hr 5 min", LibraryHubRules.RuntimeLabel(new TimeSpan(1, 5, 30)));
    }

    [TestMethod]
    public void StatsText_PluralisesAndJoinsParts()
    {
        var text = LibraryHubRules.StatsText(2, 1, "Rock", TimeSpan.FromMinutes(10));

        Assert.AreEqual("2 songs \u00B7 1 album \u00B7 Rock \u00B7 10 min", text);
    }

    [TestMethod]
    public void StatsText_OmitsGenre_WhenBlank()
    {
        var text = LibraryHubRules.StatsText(1, 1, "  ", TimeSpan.FromMinutes(3));

        Assert.AreEqual("1 song \u00B7 1 album \u00B7 3 min", text);
    }

    private static IndexedMediaItem Item(string extension) =>
        new(Path: "C:\\media\\file" + extension, Name: "file", Extension: extension, SizeBytes: 1, Modified: DateTimeOffset.UnixEpoch);
}
