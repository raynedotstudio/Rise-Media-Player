using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Rise.App.Player;

// One YouTube search hit from yt-dlp. ChannelId is empty when yt-dlp doesn't report it.
internal sealed record YtDlpVideo(string Id, string Title, string Channel, string ChannelId, TimeSpan Duration);

// mpv hands YouTube links to yt-dlp. Without it on PATH those links cannot play.
internal static class YtDlp
{
    private static readonly Lazy<bool> installed = new(FindOnPath);

    internal static bool IsInstalled() => installed.Value;

    // Returns the watch URL of the official YouTube Music upload for the Apple track, or null when none is found.
    // Prefers the track from the matching official album, then falls back to the best scored search hit.
    internal static async Task<string?> ResolveTrackAsync(AppleMusicTrack track)
    {
        if (!IsInstalled()) return null;

        var albumTrackId = await FindInOfficialAlbumAsync(track);
        if (albumTrackId != null) return YouTubeMusicSearch.WatchUrl(albumTrackId);

        var hits = await RunRawAsync(["--flat-playlist", "--dump-json", "--playlist-end", "10", YouTubeMusicSearch.SearchUrl(AppleMusicLinkParser.BuildSearchQuery(track))]);
        var videoIds = hits.Select(hit => hit.Id).Where(YouTubeMusicSearch.IsVideoId).ToList();
        if (videoIds.Count == 0) return null;

        var candidates = await FetchCandidatesAsync(videoIds);
        var bestId = YouTubeMatchScorer.PickBest(track, candidates);
        return bestId is null ? null : YouTubeMusicSearch.WatchUrl(bestId);
    }

    // Searches for the Apple album, then looks for a YouTube Music album with the same name that holds the track.
    private static async Task<string?> FindInOfficialAlbumAsync(AppleMusicTrack track)
    {
        if (string.IsNullOrWhiteSpace(track.Album)) return null;

        var albumQuery = $"{track.Artist} {track.Album}";
        var hits = await RunRawAsync(["--flat-playlist", "--dump-json", "--playlist-end", "10", YouTubeMusicSearch.SearchUrl(albumQuery)]);
        var albumUrls = hits.Select(hit => hit.Url)
            .Where(url => url.Contains("/browse/MPRE", StringComparison.Ordinal))
            .Take(5)
            .ToList();

        foreach (var albumUrl in albumUrls)
        {
            var entries = await RunRawAsync(["--flat-playlist", "--dump-json", albumUrl]);
            if (entries.Count == 0) continue;

            var albumTitle = entries.Select(entry => entry.PlaylistTitle).FirstOrDefault(title => title != null);
            var albumName = albumTitle == null ? null : YouTubeAlbumMatcher.AlbumName(albumTitle);
            if (albumName == null || !YouTubeAlbumMatcher.IsSameAlbum(track.Album, albumName)) continue;

            var tracks = entries.Where(entry => entry.Id != null && entry.Title != null)
                .Select(entry => (Id: entry.Id!, Title: entry.Title!));
            var trackId = YouTubeAlbumMatcher.FindTrackId(track.Title, tracks);
            if (trackId != null) return trackId;
        }
        return null;
    }

    // Reads title and duration for each video in one yt-dlp process. Flat search results omit the duration.
    private static async Task<IReadOnlyList<YouTubeCandidate>> FetchCandidatesAsync(IReadOnlyList<string> videoIds)
    {
        var lines = await RunPrintAsync("%(id)s\t%(duration)s\t%(title)s", videoIds.Select(WatchUrlFor));
        return lines
            .Select(line => line.Split('\t', 3))
            .Where(parts => parts.Length == 3)
            .Select(parts => new YouTubeCandidate(
                parts[0],
                parts[2],
                double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds)
                    ? TimeSpan.FromSeconds(seconds)
                    : TimeSpan.Zero))
            .ToList();
    }

    // Reads the title, artist, album and thumbnail of a YouTube Music watch link. Null when yt-dlp can't read it.
    internal static async Task<RemoteTrackInfo?> MusicMetadataAsync(string url)
    {
        var lines = await RunPrintAsync("%(title)s\t%(artist,uploader,channel)s\t%(album)s\t%(thumbnail)s", [url]);
        var parts = lines.FirstOrDefault()?.Split('\t', 4);
        if (parts is not { Length: 4 } || string.IsNullOrWhiteSpace(parts[0])) return null;
        return new RemoteTrackInfo(parts[0], Clean(parts[1]), Clean(parts[2]), Clean(parts[3]));
    }

    // Lists the top search hits as JSON lines with id, title, channel and duration. Empty when yt-dlp fails or is missing.
    internal static async Task<IReadOnlyList<YtDlpVideo>> SearchVideosAsync(string query, int count) =>
        string.IsNullOrWhiteSpace(query) ? Array.Empty<YtDlpVideo>()
            : ToVideos(await RunRawAsync(["--flat-playlist", "--dump-json", "--playlist-end", count.ToString(System.Globalization.CultureInfo.InvariantCulture), "--default-search", "ytsearch", "--", query]));

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> UploadYears = new(StringComparer.Ordinal);

    // Upload years for many videos in one yt-dlp process. Flat search results omit upload dates. Cached per video for the session. Unknown videos map to 0.
    internal static async Task<IReadOnlyDictionary<string, int>> UploadYearsAsync(IReadOnlyList<string> videoIds)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var id in videoIds.Distinct(StringComparer.Ordinal))
        {
            if (UploadYears.TryGetValue(id, out var cached)) result[id] = cached;
            else missing.Add(id);
        }
        if (missing.Count == 0) return result;

        foreach (var line in await RunPrintAsync("%(id)s %(upload_date)s", missing.Select(WatchUrlFor)))
        {
            var parts = line.Split(' ', 2);
            if (parts.Length != 2 || parts[1].Length < 4) continue;
            var year = int.TryParse(parts[1].AsSpan(0, 4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var y) ? y : 0;
            UploadYears[parts[0]] = year;
            result[parts[0]] = year;
        }

        foreach (var id in missing) result.TryAdd(id, 0);
        return result;
    }

    // Lists a channel's uploads from its /videos tab, newest first. Empty when yt-dlp fails or the channel is unknown.
    internal static async Task<IReadOnlyList<YtDlpVideo>> ListChannelVideosAsync(string channelId, int count) =>
        ToVideos(await RunRawAsync(
            ["--flat-playlist", "--dump-json", "--playlist-end", count.ToString(System.Globalization.CultureInfo.InvariantCulture), $"https://www.youtube.com/channel/{channelId}/videos"]));

    // A raw yt-dlp entry from a search or playlist. Album entries carry their own playlist title.
    private sealed record RawEntry(string? Id, string? Title, string Url, string? PlaylistTitle, string? Channel, string? ChannelId, TimeSpan Duration);

    private static async Task<IReadOnlyList<RawEntry>> RunRawAsync(string[] arguments)
    {
        if (!IsInstalled()) return Array.Empty<RawEntry>();

        var output = await RunAsync(["--no-warnings", .. arguments]);
        return output is null ? Array.Empty<RawEntry>() : ParseRawLines(output);
    }

    // Runs yt-dlp with --print over the given URLs in one process and returns each non-empty output line.
    private static async Task<IReadOnlyList<string>> RunPrintAsync(string template, IEnumerable<string> urls)
    {
        if (!IsInstalled()) return Array.Empty<string>();

        var arguments = new List<string> { "--no-warnings", "--skip-download", "--print", template };
        arguments.AddRange(urls);
        var output = await RunAsync(arguments);
        return output?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? Array.Empty<string>();
    }

    // Returns stdout, or null when yt-dlp is missing, fails or exits non-zero.
    private static async Task<string?> RunAsync(IEnumerable<string> arguments)
    {
        try
        {
            var psi = new ProcessStartInfo("yt-dlp")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments) psi.ArgumentList.Add(argument);

            using var process = Process.Start(psi);
            if (process is null) return null;

            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            return process.ExitCode == 0 ? output : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string WatchUrlFor(string videoId) => $"https://www.youtube.com/watch?v={videoId}";

    // yt-dlp prints the literal text "NA" for fields it doesn't have.
    private static string Clean(string value) => value is "NA" or "None" ? string.Empty : value;

    private static List<RawEntry> ParseRawLines(string output)
    {
        var entries = new List<RawEntry>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var duration = root.TryGetProperty("duration", out var durationProp) && durationProp.TryGetDouble(out var seconds)
                    ? TimeSpan.FromSeconds(seconds)
                    : TimeSpan.Zero;
                entries.Add(new RawEntry(
                    ReadString(root, "id"),
                    ReadString(root, "title"),
                    ReadString(root, "url") ?? string.Empty,
                    ReadString(root, "playlist_title"),
                    ReadString(root, "channel") ?? ReadString(root, "uploader"),
                    ReadString(root, "channel_id"),
                    duration));
            }
            catch (JsonException) { }
        }
        return entries;
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static List<YtDlpVideo> ToVideos(IReadOnlyList<RawEntry> entries)
    {
        var videos = new List<YtDlpVideo>();
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || string.IsNullOrWhiteSpace(entry.Title)) continue;
            videos.Add(new YtDlpVideo(entry.Id, entry.Title, entry.Channel ?? string.Empty, entry.ChannelId ?? string.Empty, entry.Duration));
        }
        return videos;
    }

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
