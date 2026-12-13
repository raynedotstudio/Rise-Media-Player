using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Rise.App.Player.Tests;

[TestClass]
public sealed class MpvValuesTests
{
    [TestMethod]
    [DataRow("yes", true)]
    [DataRow("1", true)]
    [DataRow("no", false)]
    [DataRow("0", false)]
    [DataRow("", false)]
    public void IsEnabled_ReadsMpvFlags(string value, bool expected)
    {
        Assert.AreEqual(expected, MpvValues.IsEnabled(value));
    }

    [TestMethod]
    public void ToFlag_WritesYesOrNo()
    {
        Assert.AreEqual("yes", MpvValues.ToFlag(true));
        Assert.AreEqual("no", MpvValues.ToFlag(false));
    }

    [TestMethod]
    [DataRow("1.5", 1.5)]
    [DataRow("0", 0)]
    [DataRow("-2", 0)]
    [DataRow("abc", 0)]
    public void ParsePositive_ReturnsZeroUnlessPositive(string value, double expected)
    {
        Assert.AreEqual(expected, MpvValues.ParsePositive(value), 0.0001);
    }

    [TestMethod]
    public void TryParseFinite_AllowsNegativeButRejectsNonFinite()
    {
        Assert.IsTrue(MpvValues.TryParseFinite("-0.25", out var negative));
        Assert.AreEqual(-0.25, negative, 0.0001);
        Assert.IsFalse(MpvValues.TryParseFinite("NaN", out _));
        Assert.IsFalse(MpvValues.TryParseFinite("", out _));
    }

    [TestMethod]
    public void FormatDelay_UsesInvariantThreeDecimals()
    {
        Assert.AreEqual("1.25", MpvValues.FormatDelay(1.25));
    }
}

[TestClass]
public sealed class VideoFilterChainTests
{
    [TestMethod]
    public void Build_ReturnsEmptyWhenNothingEnabled()
    {
        Assert.AreEqual(string.Empty, VideoFilterChain.Build(new Dictionary<string, double>(), false));
    }

    [TestMethod]
    public void Build_SkipsZeroAdjustmentsAndAppendsYadif()
    {
        var adjustments = new Dictionary<string, double> { ["brightness"] = 10, ["contrast"] = 0 };
        Assert.AreEqual("eq=brightness=10.00,yadif", VideoFilterChain.Build(adjustments, true));
    }

    [TestMethod]
    public void Build_JoinsMultipleAdjustmentsWithColons()
    {
        var adjustments = new Dictionary<string, double> { ["brightness"] = -5, ["hue"] = 2.5 };
        Assert.AreEqual("eq=brightness=-5.00:hue=2.50", VideoFilterChain.Build(adjustments, false));
    }
}
