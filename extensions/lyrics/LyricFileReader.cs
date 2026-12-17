using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Rise.Lyrics;

internal static class LyricFileReader
{
    private static readonly string[] EmbeddableExtensions = { ".mp3", ".flac", ".ogg", ".oga", ".opus", ".m4a", ".m4b", ".mp4" };

    // Only local files can carry sidecars or tags. Streams and URLs skip all TagLib work.
    private static bool IsLocalFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) && !path.Contains("://", StringComparison.Ordinal) && File.Exists(path);

    // Reads a sidecar .elrc/.lrc file first, then the embedded lyrics tag.
    internal static IReadOnlyList<LyricLine> Load(string mediaPath)
    {
        if (!IsLocalFile(mediaPath)) return Array.Empty<LyricLine>();
        foreach (var ext in new[] { ".elrc", ".lrc" })
        {
            try
            {
                var lrcPath = Path.ChangeExtension(mediaPath, ext);
                if (!string.IsNullOrWhiteSpace(lrcPath) && File.Exists(lrcPath))
                    return LrcParser.Parse(File.ReadAllText(lrcPath));
            }
            catch { }
        }

        try
        {
            using var tagFile = TagLib.File.Create(mediaPath);
            var embedded = tagFile.Tag?.Lyrics;
            if (!string.IsNullOrWhiteSpace(embedded))
                return LrcParser.Parse(embedded);
        }
        catch { }

        return Array.Empty<LyricLine>();
    }

    internal static IReadOnlyList<string> ReadComposers(string path)
    {
        if (!IsLocalFile(path)) return Array.Empty<string>();
        try
        {
            using var tagFile = TagLib.File.Create(path);
            return tagFile.Tag.Composers?.Where(w => !string.IsNullOrWhiteSpace(w)).ToArray() ?? Array.Empty<string>();
        }
        catch { return Array.Empty<string>(); }
    }

    internal static int GetDurationSeconds(string path)
    {
        if (!IsLocalFile(path)) return 0;
        try
        {
            using var file = TagLib.File.Create(path);
            return (int)Math.Round(file.Properties?.Duration.TotalSeconds ?? 0);
        }
        catch { return 0; }
    }

    // Writes line-level LRC into the file's lyrics tag. Only runs when the file has no lyrics yet.
    internal static void TryEmbed(string path, string syncedText)
    {
        if (!IsLocalFile(path)) return;
        try
        {
            if (!EmbeddableExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) || string.IsNullOrWhiteSpace(syncedText)) return;
            var info = new FileInfo(path);
            if (!info.Exists || info.IsReadOnly) return;

            using var file = TagLib.File.Create(path);
            if (!string.IsNullOrWhiteSpace(file.Tag.Lyrics)) return;
            file.Tag.Lyrics = syncedText;
            file.Save();
        }
        catch { }
    }
}
