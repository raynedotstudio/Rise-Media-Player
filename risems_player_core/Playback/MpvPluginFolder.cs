using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Rise.App.Player;

internal static class PlaybackLimits
{
    public const int MaxCrossfadeSeconds = 12;
}

internal static class MpvPluginFolder
{
    internal static string GetScriptsFolder(string? localFolderOverride = null)
    {
        var baseDir = localFolderOverride
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiseMediaPlayer");
        var dir = Path.Combine(baseDir, "mpv", "scripts");
        Directory.CreateDirectory(dir);
        return dir;
    }

    internal static IReadOnlyList<string> ListPlugins(string? localFolderOverride = null)
    {
        try
        {
            var dir = GetScriptsFolder(localFolderOverride);
            return Directory.EnumerateFiles(dir)
                .Where(IsSupportedPlugin)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    internal static bool IsSupportedPlugin(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".lua" or ".js" or ".dll";
}
