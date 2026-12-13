using System;

namespace Rise.Player.Extensions;

// A menu entry an extension adds to the player's Extensions menu. Activating it calls the request named by Command.
public sealed record ExtensionMenuItem(
    string Title,
    string Command,
    string? Glyph = null,
    ExtensionShortcut? Shortcut = null);

// A keyboard shortcut for a menu entry. Key is the name of a VirtualKey, e.g. "I" or "F1".
public sealed record ExtensionShortcut(string Key, bool Ctrl = false, bool Shift = false);
