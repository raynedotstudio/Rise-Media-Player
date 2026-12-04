using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Rise.Lyrics;

namespace Rise.App.Player;

// Looks up lyrics on LRCLIB (https://lrclib.net), preferring word-level timing and falling back to line-level LRC.
internal static class OnlineLyrics
{
    private const string GetUrl = "https://lrclib.net/api/get";
    private static readonly string[] EmbeddableExtensions = { ".mp3", ".flac", ".ogg", ".oga", ".opus", ".m4a", ".m4b", ".mp4" };
    private static readonly HttpClient Http = CreateClient();

    internal sealed record Result(IReadOnlyList<LyricLine> Lines, string SyncedText);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RiseMediaPlayer/1.0 (https://github.com/raynedotstudio/Rise-Media-Player)");
        return client;
    }

    internal static bool CanEmbed(string path) =>
        EmbeddableExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    // Returns LRCLIB's plain (unsynced) lyrics for the track, which keep the spaces between words. Used as a spacing reference.
    internal static async Task<string?> TryFetchPlainAsync(string path, string title, string artist, string album)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) return null;

        try
        {
            var duration = await Task.Run(() => GetDurationSeconds(path));
            var query = new List<string>
            {
                "track_name=" + Uri.EscapeDataString(title),
                "artist_name=" + Uri.EscapeDataString(artist)
            };
            if (!string.IsNullOrWhiteSpace(album))
                query.Add("album_name=" + Uri.EscapeDataString(album));
            if (duration is >= 1 and <= 3600)
                query.Add("duration=" + duration.ToString(CultureInfo.InvariantCulture));

            using var response = await Http.GetAsync(GetUrl + "?" + string.Join("&", query));
            if (!response.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            return root.TryGetProperty("plainLyrics", out var plain) && plain.ValueKind == JsonValueKind.String
                ? plain.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    internal static async Task<Result?> TryFetchAsync(string path, string title, string artist, string album)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) return null;

        try
        {
            var duration = await Task.Run(() => GetDurationSeconds(path));
            var query = new List<string>
            {
                "track_name=" + Uri.EscapeDataString(title),
                "artist_name=" + Uri.EscapeDataString(artist)
            };
            if (!string.IsNullOrWhiteSpace(album))
                query.Add("album_name=" + Uri.EscapeDataString(album));
            if (duration is >= 1 and <= 3600)
                query.Add("duration=" + duration.ToString(CultureInfo.InvariantCulture));

            using var response = await Http.GetAsync(GetUrl + "?" + string.Join("&", query));
            if (!response.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            if (root.TryGetProperty("instrumental", out var instrumental) && instrumental.ValueKind == JsonValueKind.True)
                return null;

            var synced = root.TryGetProperty("syncedLyrics", out var syncedEl) && syncedEl.ValueKind == JsonValueKind.String
                ? syncedEl.GetString() ?? ""
                : "";

            if (root.TryGetProperty("hasWordSync", out var hasWordSync) && hasWordSync.ValueKind == JsonValueKind.True &&
                root.TryGetProperty("lyricsfile", out var lyricsfile) && lyricsfile.ValueKind == JsonValueKind.String)
            {
                var wordLines = LyricsfileParser.Parse(lyricsfile.GetString());
                if (wordLines.Any(l => l.HasWordTiming))
                    return new Result(wordLines, synced);
            }

            if (string.IsNullOrWhiteSpace(synced)) return null;
            var lines = LrcParser.Parse(synced);
            return lines.Count == 0 ? null : new Result(lines, synced);
        }
        catch
        {
            return null;
        }
    }

    // Writes line-level LRC into the file's lyrics tag. Only runs when the file has no lyrics yet.
    internal static void TryEmbed(string path, string syncedText)
    {
        try
        {
            if (!CanEmbed(path) || string.IsNullOrWhiteSpace(syncedText)) return;
            var info = new FileInfo(path);
            if (!info.Exists || info.IsReadOnly) return;

            using var file = TagLib.File.Create(path);
            if (!string.IsNullOrWhiteSpace(file.Tag.Lyrics)) return;
            file.Tag.Lyrics = syncedText;
            file.Save();
        }
        catch { }
    }

    private static int GetDurationSeconds(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path);
            return (int)Math.Round(file.Properties?.Duration.TotalSeconds ?? 0);
        }
        catch { return 0; }
    }
}

// Reads the subset of the Lyricsfile YAML format needed for timing: lines[].text/start_ms and lines[].words[].text/start_ms.
internal static class LyricsfileParser
{
    internal static IReadOnlyList<LyricLine> Parse(string? yaml)
    {
        var lines = new List<LyricLine>();
        if (string.IsNullOrWhiteSpace(yaml)) return lines;

        int lineDash = -1;
        string? currentText = null;
        long currentStart = 0;
        List<LyricWord> currentWords = new();
        Dictionary<string, string>? item = null;
        bool itemIsWord = false;

        void FlushLine()
        {
            if (currentText == null) return;
            var text = currentText.Trim();
            if (text.Length > 0)
                lines.Add(new LyricLine(currentStart, text, true, currentWords.Count > 0 ? currentWords.ToArray() : null));
            currentText = null;
            currentWords = new List<LyricWord>();
        }

        void FlushItem()
        {
            if (item == null) return;
            if (item.TryGetValue("text", out var text) && item.TryGetValue("start_ms", out var startRaw) &&
                long.TryParse(startRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start))
            {
                if (itemIsWord)
                {
                    currentWords.Add(new LyricWord(start, text));
                }
                else
                {
                    FlushLine();
                    currentText = text;
                    currentStart = start;
                }
            }
            else if (!itemIsWord && item.TryGetValue("text", out var lineText))
            {
                FlushLine();
                currentText = lineText;
                currentStart = 0;
            }
            item = null;
        }

        foreach (var raw in yaml.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
        {
            var trimmed = raw.TrimEnd();
            var content = trimmed.TrimStart();
            if (content.Length == 0 || content.StartsWith('#')) continue;
            var indent = trimmed.Length - content.Length;

            bool isDash = content.StartsWith("- ", StringComparison.Ordinal) || content == "-";
            if (isDash)
            {
                FlushItem();
                itemIsWord = lineDash >= 0 && indent > lineDash;
                if (!itemIsWord) lineDash = indent;
                item = new Dictionary<string, string>(StringComparer.Ordinal);
                content = content.Length > 2 ? content[2..].TrimStart() : "";
            }

            if (item == null) continue;
            var colon = content.IndexOf(':');
            if (colon <= 0) continue;
            var key = content[..colon].Trim();
            var value = content[(colon + 1)..].Trim();
            if (value.Length == 0) continue;
            item[key] = Unquote(value);
        }

        FlushItem();
        FlushLine();
        return lines.OrderBy(l => l.TimeMs).ToArray();
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
            return value[1..^1].Replace("''", "'");
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            return value[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
        return value;
    }
}
