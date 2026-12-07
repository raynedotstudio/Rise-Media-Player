using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Rise.App.Player.Extensions;

// The loaded AMM extension. Null until one is installed and loaded. Its windows and tag work run inside the extension.
internal static class AmmExtensionHost
{
    internal static LoadedExtension? Loaded { get; set; }

    internal static bool IsLoaded => Loaded != null;

    // The player's save path. Set by the player so saves stop and reopen playback around the write.
    internal static Func<JsonElement?, Task<JsonElement?>>? SaveMediaTags { get; set; }

    // Properties menu description supplied by the extension. Null until it has been read.
    internal static string? PropertiesGlyph { get; set; }
    internal static Windows.System.VirtualKey? PropertiesKey { get; set; }
    internal static bool PropertiesCtrl { get; set; }
    internal static bool PropertiesShift { get; set; }

    // Shortcut text shown in the menu, for example "Ctrl+I". Null when the extension gives no key.
    internal static string? PropertiesShortcut =>
        PropertiesKey is { } key
            ? string.Join("+", new[] { PropertiesCtrl ? "Ctrl" : null, PropertiesShift ? "Shift" : null, key.ToString() }
                .Where(part => part != null))
            : null;

    internal static Task<JsonElement?> Invoke(string name, JsonElement? payload = null) =>
        Loaded?.Invoke(name, payload) ?? Task.FromResult<JsonElement?>(null);
}
