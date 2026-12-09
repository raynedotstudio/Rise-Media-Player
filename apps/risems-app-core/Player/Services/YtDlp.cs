using System;
using System.IO;

namespace Rise.App.Player;

// mpv hands YouTube links to yt-dlp. Without it on PATH those links cannot play.
internal static class YtDlp
{
    private static readonly Lazy<bool> installed = new(FindOnPath);

    internal static bool IsInstalled() => installed.Value;

    private static bool FindOnPath()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(dir.Trim('"'), "yt-dlp.exe"))) return true;
            }
            catch (ArgumentException) { }
        }
        return false;
    }
}
