using System;
using System.Collections.Generic;
using Rise.App.Player.Extensions;
using Rise.Lyrics;

namespace Rise.App.Player;

// Host-side lyric access. Every call returns nothing when no lyrics extension is installed.
internal static class LyricFileLoader
{
    internal static IReadOnlyList<LyricLine> LoadForMedia(string? mediaPath)
    {
        var provider = LyricsExtensionHost.Provider;
        if (provider == null || string.IsNullOrWhiteSpace(mediaPath) || MediaSource.IsStream(mediaPath) || MediaSource.IsDisc(mediaPath))
            return Array.Empty<LyricLine>();
        return provider.LoadLocal(mediaPath);
    }

    internal static IReadOnlyList<LyricLine> ParseSynced(string content)
    {
        var provider = LyricsExtensionHost.Provider;
        return provider == null ? Array.Empty<LyricLine>() : provider.ParseSynced(content);
    }

    internal static int GetDurationSeconds(string path) =>
        LyricsExtensionHost.Provider?.GetDurationSeconds(path) ?? 0;

    internal static void TryEmbed(string path, string syncedText) =>
        LyricsExtensionHost.Provider?.TryEmbed(path, syncedText);
}
