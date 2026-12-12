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

    // Returns a regular https://www.youtube.com/watch?v= URL for the top search hit, or null on failure.
    internal static async Task<string?> ResolveSearchAsync(string query)
    {
        if (!IsInstalled() || string.IsNullOrWhiteSpace(query)) return null;

        try
        {
            var psi = new ProcessStartInfo("yt-dlp")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--no-warnings");
            psi.ArgumentList.Add("--get-id");
            psi.ArgumentList.Add("--default-search");
            psi.ArgumentList.Add("ytsearch1");
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(query);

            using var process = Process.Start(psi);
            if (process is null) return null;

            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) return null;

            var id = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
            return string.IsNullOrWhiteSpace(id) ? null : $"https://www.youtube.com/watch?v={id}";
        }
        catch (Exception)
        {
            return null;
        }
    }

    // Lists the top search hits as JSON lines with id, title, channel and duration. Empty when yt-dlp fails or is missing.
    internal static Task<IReadOnlyList<YtDlpVideo>> SearchVideosAsync(string query, int count) =>
        string.IsNullOrWhiteSpace(query) ? Task.FromResult<IReadOnlyList<YtDlpVideo>>(Array.Empty<YtDlpVideo>())
            : RunListAsync(["--flat-playlist", "--dump-json", "--playlist-end", count.ToString(System.Globalization.CultureInfo.InvariantCulture), "--default-search", "ytsearch", "--", query]);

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
        if (missing.Count == 0 || !IsInstalled()) return result;

        try
        {
            var psi = new ProcessStartInfo("yt-dlp")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--no-warnings");
            psi.ArgumentList.Add("--skip-download");
            psi.ArgumentList.Add("--print");
            psi.ArgumentList.Add("%(id)s %(upload_date)s");
            foreach (var id in missing) psi.ArgumentList.Add($"https://www.youtube.com/watch?v={id}");

            using var process = Process.Start(psi);
            if (process is null) return result;

            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();

            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = line.Split(' ', 2);
                if (parts.Length != 2 || parts[1].Length < 4) continue;
                var year = int.TryParse(parts[1].AsSpan(0, 4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var y) ? y : 0;
                UploadYears[parts[0]] = year;
                result[parts[0]] = year;
            }
        }
        catch (Exception)
        {
        }

        foreach (var id in missing) result.TryAdd(id, 0);
        return result;
    }

    // Lists a channel's uploads from its /videos tab, newest first. Empty when yt-dlp fails or the channel is unknown.
    internal static Task<IReadOnlyList<YtDlpVideo>> ListChannelVideosAsync(string channelId, int count) =>
        RunListAsync(
            ["--flat-playlist", "--dump-json", "--playlist-end", count.ToString(System.Globalization.CultureInfo.InvariantCulture), $"https://www.youtube.com/channel/{channelId}/videos"]);

    private static async Task<IReadOnlyList<YtDlpVideo>> RunListAsync(string[] arguments)
    {
        if (!IsInstalled()) return Array.Empty<YtDlpVideo>();

        try
        {
            var psi = new ProcessStartInfo("yt-dlp")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--no-warnings");
            foreach (var argument in arguments) psi.ArgumentList.Add(argument);

            using var process = Process.Start(psi);
            if (process is null) return Array.Empty<YtDlpVideo>();

            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) return Array.Empty<YtDlpVideo>();
            return ParseLines(output);
        }
        catch (Exception)
        {
            return Array.Empty<YtDlpVideo>();
        }
    }

    private static List<YtDlpVideo> ParseLines(string output)
    {
        var videos = new List<YtDlpVideo>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var id = root.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                var title = root.TryGetProperty("title", out var titleProp) ? titleProp.GetString() : null;
                var channel = root.TryGetProperty("channel", out var channelProp) ? channelProp.GetString()
                    : root.TryGetProperty("uploader", out var uploaderProp) ? uploaderProp.GetString() : null;
                var channelId = root.TryGetProperty("channel_id", out var channelIdProp) ? channelIdProp.GetString() : null;
                var duration = root.TryGetProperty("duration", out var durationProp) && durationProp.TryGetDouble(out var seconds)
                    ? TimeSpan.FromSeconds(seconds)
                    : TimeSpan.Zero;
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title)) continue;
                videos.Add(new YtDlpVideo(id, title, channel ?? string.Empty, channelId ?? string.Empty, duration));
            }
            catch (JsonException) { }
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
