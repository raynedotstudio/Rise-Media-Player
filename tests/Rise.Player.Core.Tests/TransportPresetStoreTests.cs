using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rise.App.Player;
using System.Linq;

namespace Rise.Tests;

[TestClass]
public sealed class TransportPresetStoreTests
{
    [TestMethod]
    public void WithAddsANewPresetAtTheEnd()
    {
        var presets = TransportPresetStore.With(new[] { new TransportPreset("A", "x") }, "B", "y");
        CollectionAssert.AreEqual(new[] { "A", "B" }, presets.Select(p => p.Name).ToArray());
    }

    [TestMethod]
    public void WithReplacesAPresetWithTheSameName()
    {
        var presets = TransportPresetStore.With(new[] { new TransportPreset("A", "old"), new TransportPreset("B", "y") }, "A", "new");
        Assert.AreEqual(2, presets.Count);
        Assert.AreEqual("new", presets.Single(p => p.Name == "A").Layout);
    }

    [TestMethod]
    public void WithoutRemovesOnlyTheNamedPreset()
    {
        var presets = TransportPresetStore.Without(new[] { new TransportPreset("A", "x"), new TransportPreset("B", "y") }, "A");
        CollectionAssert.AreEqual(new[] { "B" }, presets.Select(p => p.Name).ToArray());
    }

    [TestMethod]
    public void SerializeThenParseRoundTrips()
    {
        var original = new[] { new TransportPreset("Minimal", "Left:Play|Center:|Right:Volume") };
        var restored = TransportPresetStore.Parse(TransportPresetStore.Serialize(original));
        CollectionAssert.AreEqual(original, restored.ToArray());
    }

    [TestMethod]
    public void ParseOfMissingOrDamagedJsonGivesNoPresets()
    {
        Assert.AreEqual(0, TransportPresetStore.Parse(null).Count);
        Assert.AreEqual(0, TransportPresetStore.Parse("not json").Count);
    }

    [TestMethod]
    public void ParseDropsEntriesWithoutAName()
    {
        var restored = TransportPresetStore.Parse("[{\"Name\":\"\",\"Layout\":\"x\"},{\"Name\":\"Ok\",\"Layout\":\"y\"}]");
        CollectionAssert.AreEqual(new[] { "Ok" }, restored.Select(p => p.Name).ToArray());
    }
}
