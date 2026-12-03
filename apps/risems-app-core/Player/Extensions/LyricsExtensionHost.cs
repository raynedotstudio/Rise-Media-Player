using Rise.Lyrics;

namespace Rise.App.Player.Extensions;

// Holds the lyrics provider and view loaded from an installed .risex extension. Null until one is installed and loaded.
internal static class LyricsExtensionHost
{
    internal static ILyricsProvider? Provider { get; set; }

    internal static ILyricsView? View { get; set; }
}
