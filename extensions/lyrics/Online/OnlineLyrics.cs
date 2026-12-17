using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Rise.Lyrics.Online;

namespace Rise.Lyrics;

// Looks up lyrics on LRCLIB (https://lrclib.net), preferring word-level timing and falling back to line-level LRC.
public static class OnlineLyrics
{
    private const string GetUrl = "https://lrclib.net/api/get";
    private static readonly HttpClient Http = CreateClient();

    public sealed record Result(IReadOnlyList<LyricLine> Lines, string SyncedText);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RiseMediaPlayer/1.0 (https://github.com/raynedotstudio/Rise-Media-Player)");
        return client;
    }

    // Returns LRCLIB's plain (unsynced) lyrics for the track, which keep the spaces between words. Used as a spacing reference.
    // durationSeconds is optional; LRCLIB uses it to pick the closest match when given.
    public static async Task<string?> TryFetchPlainAsync(string title, string artist, string album, int durationSeconds = 0, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) return null;
        if (!NetworkStatus.HasInternetAccess()) return null;

        try
        {
            using var response = await Http.GetAsync(BuildUrl(title, artist, album, durationSeconds), cancellationToken);
            if (!response.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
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

    // durationSeconds is optional; LRCLIB uses it to pick the closest match when given.
    public static async Task<Result?> TryFetchAsync(string title, string artist, string album, int durationSeconds = 0, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) return null;
        if (!NetworkStatus.HasInternetAccess()) return null;

        try
        {
            using var response = await Http.GetAsync(BuildUrl(title, artist, album, durationSeconds), cancellationToken);
            if (!response.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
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
        catch (Exception)
        {
            return null;
        }
    }

    private static string BuildUrl(string title, string artist, string album, int durationSeconds)
    {
        var query = new List<string>
        {
            "track_name=" + Uri.EscapeDataString(title),
            "artist_name=" + Uri.EscapeDataString(artist)
        };
        if (!string.IsNullOrWhiteSpace(album))
            query.Add("album_name=" + Uri.EscapeDataString(album));
        if (durationSeconds is >= 1 and <= 3600)
            query.Add("duration=" + durationSeconds.ToString(CultureInfo.InvariantCulture));
        return GetUrl + "?" + string.Join("&", query);
    }
}
