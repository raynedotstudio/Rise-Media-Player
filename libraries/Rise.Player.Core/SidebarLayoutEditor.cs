using System.Collections.Generic;
using System.Linq;

namespace Rise.App.Player;

public enum SidebarMoveKind { Top, Up, Down, Bottom }

// Edits a sidebar layout in place. Callers persist the layout after each change.
public static class SidebarLayoutEditor
{
    public static bool Move(List<SidebarSection> layout, string sectionId, string itemId, SidebarMoveKind kind)
    {
        var section = layout.First(s => s.Id == sectionId);
        var index = section.Items.FindIndex(i => i.Id == itemId);
        if (index < 0) return false;

        var entry = section.Items[index];
        section.Items.RemoveAt(index);
        var target = kind switch
        {
            SidebarMoveKind.Top => 0,
            SidebarMoveKind.Up => System.Math.Max(0, index - 1),
            SidebarMoveKind.Down => System.Math.Min(section.Items.Count, index + 1),
            _ => section.Items.Count,
        };
        section.Items.Insert(target, entry);
        return true;
    }

    public static void HideItem(List<SidebarSection> layout, string sectionId, string itemId)
    {
        var section = layout.First(s => s.Id == sectionId);
        section.Items.First(i => i.Id == itemId).Visible = false;
    }

    public static void HideSection(List<SidebarSection> layout, string sectionId)
    {
        layout.First(s => s.Id == sectionId).Visible = false;
    }
}
