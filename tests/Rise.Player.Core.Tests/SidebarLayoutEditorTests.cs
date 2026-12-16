using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rise.App.Player;

namespace Rise.Player.Core.Tests;

[TestClass]
public sealed class SidebarLayoutEditorTests
{
    private static List<string> ItemIds(List<SidebarSection> layout, string sectionId) =>
        layout.First(s => s.Id == sectionId).Items.Select(i => i.Id).ToList();

    [TestMethod]
    public void Move_Top_PlacesItemFirstInSection()
    {
        var layout = SidebarLayout.Default();

        var moved = SidebarLayoutEditor.Move(layout, SidebarLayout.SectionMusic, "genres", SidebarMoveKind.Top);

        Assert.IsTrue(moved);
        CollectionAssert.AreEqual(new[] { "genres", "songs", "albums", "artists" }, ItemIds(layout, SidebarLayout.SectionMusic));
    }

    [TestMethod]
    public void Move_Bottom_PlacesItemLastInSection()
    {
        var layout = SidebarLayout.Default();

        SidebarLayoutEditor.Move(layout, SidebarLayout.SectionMusic, "songs", SidebarMoveKind.Bottom);

        CollectionAssert.AreEqual(new[] { "albums", "artists", "genres", "songs" }, ItemIds(layout, SidebarLayout.SectionMusic));
    }

    [TestMethod]
    public void Move_Up_SwapsWithPreviousItem()
    {
        var layout = SidebarLayout.Default();

        SidebarLayoutEditor.Move(layout, SidebarLayout.SectionMusic, "artists", SidebarMoveKind.Up);

        CollectionAssert.AreEqual(new[] { "songs", "artists", "albums", "genres" }, ItemIds(layout, SidebarLayout.SectionMusic));
    }

    [TestMethod]
    public void Move_Up_OnFirstItem_LeavesOrderUnchanged()
    {
        var layout = SidebarLayout.Default();

        SidebarLayoutEditor.Move(layout, SidebarLayout.SectionMusic, "songs", SidebarMoveKind.Up);

        CollectionAssert.AreEqual(new[] { "songs", "albums", "artists", "genres" }, ItemIds(layout, SidebarLayout.SectionMusic));
    }

    [TestMethod]
    public void Move_Down_OnLastItem_LeavesOrderUnchanged()
    {
        var layout = SidebarLayout.Default();

        SidebarLayoutEditor.Move(layout, SidebarLayout.SectionMusic, "genres", SidebarMoveKind.Down);

        CollectionAssert.AreEqual(new[] { "songs", "albums", "artists", "genres" }, ItemIds(layout, SidebarLayout.SectionMusic));
    }

    [TestMethod]
    public void Move_UnknownItem_ReturnsFalse()
    {
        var layout = SidebarLayout.Default();

        var moved = SidebarLayoutEditor.Move(layout, SidebarLayout.SectionMusic, "missing", SidebarMoveKind.Top);

        Assert.IsFalse(moved);
    }

    [TestMethod]
    public void MoveToTarget_AcrossSections_InsertsAtTargetPosition()
    {
        var layout = SidebarLayout.Default();

        var moved = SidebarLayoutEditor.MoveToTarget(layout, SidebarLayout.SectionGeneral, "cd", "albums");

        Assert.IsTrue(moved);
        CollectionAssert.AreEqual(new[] { "home", "playlists", "devices", "network", "search" }, ItemIds(layout, SidebarLayout.SectionGeneral));
        CollectionAssert.AreEqual(new[] { "songs", "cd", "albums", "artists", "genres" }, ItemIds(layout, SidebarLayout.SectionMusic));
    }

    [TestMethod]
    public void MoveToTarget_UnknownTarget_ReturnsFalseAndKeepsLayout()
    {
        var layout = SidebarLayout.Default();

        var moved = SidebarLayoutEditor.MoveToTarget(layout, SidebarLayout.SectionGeneral, "cd", "missing");

        Assert.IsFalse(moved);
        CollectionAssert.AreEqual(new[] { "home", "playlists", "devices", "network", "cd", "search" }, ItemIds(layout, SidebarLayout.SectionGeneral));
    }

    [TestMethod]
    public void HideItem_MarksItemInvisibleWithoutRemovingIt()
    {
        var layout = SidebarLayout.Default();

        SidebarLayoutEditor.HideItem(layout, SidebarLayout.SectionVideos, "videos");

        var item = layout.First(s => s.Id == SidebarLayout.SectionVideos).Items.Single();
        Assert.AreEqual("videos", item.Id);
        Assert.IsFalse(item.Visible);
    }

    [TestMethod]
    public void HideSection_MarksSectionInvisible()
    {
        var layout = SidebarLayout.Default();

        SidebarLayoutEditor.HideSection(layout, SidebarLayout.SectionMusic);

        Assert.IsFalse(layout.First(s => s.Id == SidebarLayout.SectionMusic).Visible);
        Assert.IsTrue(layout.First(s => s.Id == SidebarLayout.SectionGeneral).Visible);
    }
}
