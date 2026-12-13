using System;
using System.Collections.Generic;
using System.Linq;
using Rise.Player.Extensions;
using Windows.System;

namespace Rise.App.Player.Extensions;

// Every menu item registered by the loaded extensions, in load order. The player builds its menus from this list.
internal static class ExtensionMenuRegistry
{
    private static readonly List<(ExtensionHost Host, ExtensionMenuItem Item)> entries = new();

    internal static void Add(ExtensionHost host, ExtensionMenuItem item) => entries.Add((host, item));

    internal static void RemoveExtension(string extensionId) =>
        entries.RemoveAll(entry => entry.Host.Id == extensionId);

    internal static IReadOnlyList<(ExtensionHost Host, ExtensionMenuItem Item)> Items => entries;

    // Finds the item whose shortcut matches the key press, if any.
    internal static (ExtensionHost Host, ExtensionMenuItem Item)? FindShortcut(VirtualKey key, bool ctrl, bool shift)
    {
        foreach (var entry in entries)
        {
            if (entry.Item.Shortcut is { } shortcut && MatchesShortcut(shortcut, key, ctrl, shift)) return entry;
        }
        return null;
    }

    // Shortcut text shown beside a menu item, for example "Ctrl+I". Null when the item has no shortcut.
    internal static string? ShortcutText(ExtensionShortcut? shortcut) =>
        shortcut == null
            ? null
            : string.Join("+", new[] { shortcut.Ctrl ? "Ctrl" : null, shortcut.Shift ? "Shift" : null, shortcut.Key }
                .Where(part => part != null));

    private static bool MatchesShortcut(ExtensionShortcut shortcut, VirtualKey key, bool ctrl, bool shift) =>
        Enum.TryParse<VirtualKey>(shortcut.Key, true, out var shortcutKey)
        && key == shortcutKey && ctrl == shortcut.Ctrl && shift == shortcut.Shift;
}
