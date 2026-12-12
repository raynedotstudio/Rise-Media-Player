using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;
using Rise.App.Player.Hub;
using Rise.App.Player.Services;

namespace Rise.App.Player;

internal enum ArtistArtKind
{
    Photo,
    Logo
}

// Hero media for an artist page: a streamed header video and/or Apple's background colour.
internal sealed record ArtistHeroMedia(Uri? Video, Color? BackgroundColor);

internal sealed record MusicVideoItem(string Title, string Album, uint TrackNumber, TimeSpan Duration, string Stream, string? ArtworkUrl);

// Fetches artist photos from the Apple Music artist page (mzstatic CDN) when the Internet artist art setting is on.
// Results are cached to disk and returned as a URI, following the AlbumCardArtwork pattern.
internal static class ArtistCardArtwork
{
    // Apple serves the embedded artist data only to browser-like requests.
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

    private static readonly string CacheFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RiseMediaPlayer",
        "artwork",
        "artists");

    private static readonly Dictionary<string, Task<Uri?>> Cache = new();
    // Caps simultaneous network calls so a long list doesn't flood the connection.
    private static readonly SemaphoreSlim Concurrency = new(6, 6);

    private static readonly HttpClient Http = CreateClient();

    internal static void ClearMemory()
    {
        lock (Cache) Cache.Clear();
    }

    public static async Task<Uri?> LoadAsync(string artistName, ArtistArtKind kind, IPlayerSettings settings)
    {
        if (!settings.InternetArtistArt || string.IsNullOrWhiteSpace(artistName))
        {
            return null;
        }

        var name = artistName.Trim();
        var key = kind + ":" + name.ToLowerInvariant();
        Task<Uri?> task;
        lock (Cache)
        {
            if (!Cache.TryGetValue(key, out var cached))
            {
                cached = FetchAsync(name, kind, settings.CacheArtistArt);
                Cache[key] = cached;
            }
            task = cached;
        }

        var uri = await task.ConfigureAwait(true);
        if (uri is null)
        {
            // Failures are not kept, so a later view can retry once the network is back.
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out var current) && current == task) Cache.Remove(key);
            }
        }
        return uri;
    }

    private static async Task<Uri?> FetchAsync(string artistName, ArtistArtKind kind, bool cacheToDisk)
    {
        try
        {
            var folder = ArtworkCache.FolderFor(CacheFolder, cacheToDisk);
            var cachedPath = Path.Combine(folder, CreateCacheKey(artistName, kind) + ".img");
            if (File.Exists(cachedPath)) return new Uri(cachedPath);

            var imageUrl = await FindImageUrlAsync(artistName, kind).ConfigureAwait(false);
            if (imageUrl is null) return null;

            var bytes = await SendAsync(imageUrl).ConfigureAwait(false);
            if (bytes is null || bytes.Length == 0) return null;

            Directory.CreateDirectory(folder);
            var tempPath = cachedPath + ".tmp";
            await File.WriteAllBytesAsync(tempPath, bytes).ConfigureAwait(false);
            File.Move(tempPath, cachedPath, overwrite: true);
            return new Uri(cachedPath);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return null;
        }
    }

    // Fetches the artist's Apple Music biography text, or null when the artist page has none.
    internal static async Task<string?> LoadBioAsync(string artistName)
    {
        if (string.IsNullOrWhiteSpace(artistName)) return null;

        var term = Uri.EscapeDataString(artistName.Trim());
        var search = await GetJsonAsync($"https://itunes.apple.com/search?term={term}&entity=musicArtist&limit=5").ConfigureAwait(false);
        if (search is null || !search.Value.TryGetProperty("results", out var results)) return null;

        foreach (var artist in results.EnumerateArray())
        {
            if (!artist.TryGetProperty("artistName", out var name) ||
                !string.Equals(name.GetString(), artistName.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (!artist.TryGetProperty("artistLinkUrl", out var link)) continue;
            if (link.GetString() is not { Length: > 0 } pageUrl) continue;

            var html = await SendStringAsync(new Uri(pageUrl)).ConfigureAwait(false);
            if (html is null) continue;
            var match = Regex.Match(html, @"<script type=""application/json"" id=""serialized-server-data"">(.*?)</script>", RegexOptions.Singleline);
            if (!match.Success) continue;

            using var document = JsonDocument.Parse(match.Groups[1].Value);
            var bio = FindBio(document.RootElement);
            if (bio is not null) return bio;
        }

        return null;
    }

    // Apple's "Similar Artists" shelf on the artist page. Returns the names in Apple's order.
    internal static async Task<IReadOnlyList<string>> LoadSimilarArtistsAsync(string artistName)
    {
        var names = new List<string>();
        if (string.IsNullOrWhiteSpace(artistName)) return names;

        var term = Uri.EscapeDataString(artistName.Trim());
        var search = await GetJsonAsync($"https://itunes.apple.com/search?term={term}&entity=musicArtist&limit=5").ConfigureAwait(false);
        if (search is null || !search.Value.TryGetProperty("results", out var results)) return names;

        foreach (var artist in results.EnumerateArray())
        {
            if (!artist.TryGetProperty("artistName", out var name) ||
                !string.Equals(name.GetString(), artistName.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (!artist.TryGetProperty("artistLinkUrl", out var link)) continue;
            if (link.GetString() is not { Length: > 0 } pageUrl) continue;

            var html = await SendStringAsync(new Uri(pageUrl)).ConfigureAwait(false);
            if (html is null) continue;
            var match = Regex.Match(html, @"<script type=""application/json"" id=""serialized-server-data"">(.*?)</script>", RegexOptions.Singleline);
            if (!match.Success) continue;

            using var document = JsonDocument.Parse(match.Groups[1].Value);
            CollectSimilarArtistNames(document.RootElement, names);
            if (names.Count > 0) return names;
        }

        return names;
    }

    // Finds the bubble shelf whose header is "Similar Artists" and reads each artist's title.
    private static void CollectSimilarArtistNames(JsonElement element, List<string> names)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("header", out var header) &&
                header.ValueKind == JsonValueKind.Object &&
                header.TryGetProperty("item", out var item) &&
                item.TryGetProperty("titleLink", out var titleLink) &&
                titleLink.TryGetProperty("title", out var shelfTitle) &&
                string.Equals(shelfTitle.GetString(), "Similar Artists", StringComparison.OrdinalIgnoreCase) &&
                element.TryGetProperty("items", out var items) &&
                items.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in items.EnumerateArray())
                {
                    if (entry.TryGetProperty("title", out var title) && title.GetString() is { Length: > 0 } text && !names.Contains(text))
                        names.Add(text);
                }
                return;
            }

            foreach (var property in element.EnumerateObject())
            {
                CollectSimilarArtistNames(property.Value, names);
                if (names.Count > 0) return;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
            {
                CollectSimilarArtistNames(child, names);
                if (names.Count > 0) return;
            }
        }
    }

    // The artist header item carries the biography as a plain string beside its artwork.
    private static string? FindBio(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("bio", out var bio) && bio.ValueKind == JsonValueKind.String && bio.GetString() is { Length: > 0 } text)
                return text;

            foreach (var property in element.EnumerateObject())
            {
                var found = FindBio(property.Value);
                if (found is not null) return found;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = FindBio(item);
                if (found is not null) return found;
            }
        }

        return null;
    }

    // The iTunes search resolves the name to an Apple Music artist page; the page's embedded data holds the artwork.
    // Streamed, not cached: the hero plays the artist's Apple Music header video when one exists.
    // Also returns Apple's artist background colour when the page sets one.
    internal static async Task<ArtistHeroMedia?> LoadHeroMediaAsync(string artistName, IPlayerSettings settings)
    {
        if (!settings.InternetArtistArt || string.IsNullOrWhiteSpace(artistName)) return null;

        var term = Uri.EscapeDataString(artistName.Trim());
        var search = await GetJsonAsync($"https://itunes.apple.com/search?term={term}&entity=musicArtist&limit=5").ConfigureAwait(false);
        if (search is null || !search.Value.TryGetProperty("results", out var results)) return null;

        foreach (var artist in results.EnumerateArray())
        {
            if (!artist.TryGetProperty("artistName", out var name) ||
                !string.Equals(name.GetString(), artistName.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (!artist.TryGetProperty("artistLinkUrl", out var link)) continue;
            if (link.GetString() is not { Length: > 0 } pageUrl) continue;

            var html = await SendStringAsync(new Uri(pageUrl)).ConfigureAwait(false);
            if (html is null) continue;
            var match = Regex.Match(html, @"<script type=""application/json"" id=""serialized-server-data"">(.*?)</script>", RegexOptions.Singleline);
            if (!match.Success) continue;

            using var document = JsonDocument.Parse(match.Groups[1].Value);
            var master = settings.AnimatedArt ? FindVideoUrl(document.RootElement) : null;
            var video = master is null ? null : await ResolveBestVariantAsync(master).ConfigureAwait(false) ?? master;
            var background = FindBackground(document.RootElement);
            if (video is not null || background is not null) return new ArtistHeroMedia(video, background);
        }

        return null;
    }

    // Music videos come from the artist's own YouTube channel. The channel is found first, then its uploads are listed.
    // Only titles containing "Official Music Video" are kept. Empty when yt-dlp is missing or the option is off.
    internal static Task<IReadOnlyList<MusicVideoItem>> LoadMusicVideosAsync(string artistName, IPlayerSettings settings)
    {
        if (!settings.InternetArtistArt || !settings.ArtistMusicVideos || !YtDlp.IsInstalled() || string.IsNullOrWhiteSpace(artistName)) return Task.FromResult<IReadOnlyList<MusicVideoItem>>(Array.Empty<MusicVideoItem>());

        var artist = artistName.Trim();
        return MusicVideoCache.GetOrAdd(artist, FetchArtistMusicVideosAsync);
    }

    // Shared per artist for the session, so the album and artist pages reuse one channel lookup and one listing.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<IReadOnlyList<MusicVideoItem>>> MusicVideoCache = new(StringComparer.OrdinalIgnoreCase);

    // Searches each track on the album by name, so older albums are not limited to the channel's newest uploads.
    // Display only: drops "Official Music Video" with its brackets, and the artist name, from a video title. Stream URLs are unchanged.
    internal static string CleanMusicVideoTitle(string title, string artist)
    {
        var text = Regex.Replace(title, @"\s*[\(\[\{]?\s*official\s+music\s+video\s*[\)\]\}]?", " ", RegexOptions.IgnoreCase);
        if (!string.IsNullOrWhiteSpace(artist)) text = Regex.Replace(text, Regex.Escape(artist.Trim()), " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\s{2,}", " ");
        return text.Trim(' ', '-', '|', ':', '\u2013', '\u2014');
    }

    // Builds the music-video cards for an artist or album page. Thumbnails are the YouTube video frames.
    internal static List<LibraryHubEntry> CreateMusicVideoEntries(IReadOnlyList<MusicVideoItem> videos, string artist, Action<LibraryHubEntry> play)
    {
        var entries = new List<LibraryHubEntry>(videos.Count);
        foreach (var video in videos)
        {
            var entry = new LibraryHubEntry
            {
                Title = CleanMusicVideoTitle(video.Title, artist),
                Album = video.Album,
                Artist = artist,
                TrackNumber = video.TrackNumber,
                Duration = video.Duration,
                Paths = new[] { video.Stream },
            };
            entry.Card.ArtVisibility = Visibility.Visible;
            entry.Card.PlaceholderVisibility = Visibility.Collapsed;
            entry.PlayCommand = new RelayCommand(() => play(entry));
            if (Uri.TryCreate(video.ArtworkUrl, UriKind.Absolute, out var uri))
            {
                LibraryHubController.ApplyCover(entry.Card, uri);
            }
            entries.Add(entry);
        }
        return entries;
    }

    // Searches each track by name. A hit must have "Official Music Video" and the track name in its title. When the album
    // year is known, the best hit per track must also have been uploaded within one year of it. Years are looked up in one batch.
    internal static async Task<IReadOnlyList<MusicVideoItem>> FindAlbumMusicVideosAsync(string artistName, IReadOnlyList<string> trackTitles, uint albumYear, IPlayerSettings settings)
    {
        if (!settings.InternetArtistArt || !settings.ArtistMusicVideos || !YtDlp.IsInstalled() || string.IsNullOrWhiteSpace(artistName)) return Array.Empty<MusicVideoItem>();

        var artist = artistName.Trim();
        var searches = trackTitles
            .Select(t => t.Trim())
            .Where(t => t.Length >= 4)
            .Select(async track =>
            {
                var hits = await YtDlp.SearchVideosAsync($"{artist} {track} official music video", 10);
                return hits
                    .Where(v => v.Duration >= TimeSpan.FromSeconds(90))
                    .Where(v => v.Title.Contains("official music video", StringComparison.OrdinalIgnoreCase) && v.Title.Contains(track, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(v => ScoreTitle(v.Title, artist))
                    .Take(8)
                    .ToList();
            })
            .ToArray();

        var candidates = (await Task.WhenAll(searches)).SelectMany(c => c).GroupBy(v => v.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();
        if (albumYear != 0)
        {
            var years = await YtDlp.UploadYearsAsync(candidates.Select(c => c.Id).ToList());
            candidates = candidates.Where(c => years.TryGetValue(c.Id, out var y) && y != 0 && Math.Abs(y - (int)albumYear) <= 1).ToList();
        }

        return candidates
            .Select(v => new MusicVideoItem(v.Title, string.Empty, 0u, v.Duration, MediaSource.YtdlSearch($"https://www.youtube.com/watch?v={v.Id}"), $"https://i.ytimg.com/vi/{v.Id}/hqdefault.jpg"))
            .ToList();
    }

    private static async Task<IReadOnlyList<MusicVideoItem>> FetchArtistMusicVideosAsync(string artist)
    {
        var channelId = await FindArtistChannelIdAsync(artist);
        if (channelId is null) return Array.Empty<MusicVideoItem>();

        var uploads = await YtDlp.ListChannelVideosAsync(channelId, 60);
        return uploads
            .Where(v => v.Duration >= TimeSpan.FromSeconds(90))
            .Where(v => v.Title.Contains("official music video", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(v => ScoreTitle(v.Title, artist))
            .Take(8)
            .Select(v => new MusicVideoItem(v.Title, string.Empty, 0u, v.Duration, MediaSource.YtdlSearch($"https://www.youtube.com/watch?v={v.Id}"), $"https://i.ytimg.com/vi/{v.Id}/hqdefault.jpg"))
            .ToList();
    }

    // Finds the artist's channel from search hits. Only a channel named after the artist counts, and the most frequent one wins.
    private static async Task<string?> FindArtistChannelIdAsync(string artist)
    {
        var hits = await YtDlp.SearchVideosAsync($"{artist} official music video", 15);
        return hits
            .Where(h => !string.IsNullOrEmpty(h.ChannelId) && IsArtistChannel(h.Channel, artist))
            .GroupBy(h => h.ChannelId, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();
    }

    private static bool IsArtistChannel(string channel, string artist)
    {
        var name = channel.Trim();
        return string.Equals(name, artist, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, artist + " - Topic", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, artist + "VEVO", StringComparison.OrdinalIgnoreCase);
    }

    private static int ScoreTitle(string title, string artist)
    {
        var score = 0;
        if (title.Contains(artist, StringComparison.OrdinalIgnoreCase)) score += 2;
        if (title.Contains("official", StringComparison.OrdinalIgnoreCase)) score += 1;
        if (title.Contains("video", StringComparison.OrdinalIgnoreCase)) score += 1;
        return score;
    }
    // Reads Apple's album page for the animated album art and the album's background colour. Returns null when neither exists.
    internal static async Task<ArtistHeroMedia?> LoadAlbumHeroMediaAsync(string albumTitle, string artistName, IPlayerSettings settings)
    {
        if (!settings.InternetArtistArt || string.IsNullOrWhiteSpace(albumTitle)) return null;

        var term = Uri.EscapeDataString($"{artistName} {albumTitle}".Trim());
        var search = await GetJsonAsync($"https://itunes.apple.com/search?term={term}&entity=album&limit=5").ConfigureAwait(false);
        if (search is null || !search.Value.TryGetProperty("results", out var results)) return null;

        foreach (var album in results.EnumerateArray())
        {
            if (!album.TryGetProperty("collectionName", out var name) ||
                !string.Equals(name.GetString(), albumTitle.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (!album.TryGetProperty("collectionViewUrl", out var link)) continue;
            if (link.GetString() is not { Length: > 0 } pageUrl) continue;

            var html = await SendStringAsync(new Uri(pageUrl)).ConfigureAwait(false);
            if (html is null) continue;
            var match = Regex.Match(html, @"<script type=""application/json"" id=""serialized-server-data"">(.*?)</script>", RegexOptions.Singleline);
            if (!match.Success) continue;

            using var document = JsonDocument.Parse(match.Groups[1].Value);
            var master = settings.AnimatedArt ? FindVideoUrl(document.RootElement) : null;
            var video = master is null ? null : await ResolveBestVariantAsync(master).ConfigureAwait(false) ?? master;
            var background = FindBackground(document.RootElement);
            if (video is not null || background is not null) return new ArtistHeroMedia(video, background);
        }

        return null;
    }

    // Prefers the wide video preview frame's background (matches the header video), then colorBackdropArtwork.
    private static Color? FindBackground(JsonElement element) =>
        FindPaletteUnder(element, "wideVideoArtwork") ?? FindPaletteUnder(element, "colorBackdropArtwork");

    // Reads the first bgColor beneath the named artwork key.
    private static Color? FindPaletteUnder(JsonElement element, string key)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(key, out var artwork) && artwork.ValueKind == JsonValueKind.Object)
            {
                var background = FindPaletteIn(artwork);
                if (background is not null) return background;
            }

            foreach (var property in element.EnumerateObject())
            {
                var found = FindPaletteUnder(property.Value, key);
                if (found is not null) return found;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = FindPaletteUnder(item, key);
                if (found is not null) return found;
            }
        }

        return null;
    }

    // Finds the first bgColor beneath the element.
    private static Color? FindPaletteIn(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("bgColor", out var bg) &&
                ParseHex(bg.GetString()) is { } background)
            {
                return background;
            }

            foreach (var property in element.EnumerateObject())
            {
                var found = FindPaletteIn(property.Value);
                if (found is not null) return found;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = FindPaletteIn(item);
                if (found is not null) return found;
            }
        }

        return null;
    }

    // Parses Apple's 6-digit hex colour (no #).
    private static Color? ParseHex(string? hex)
    {
        if (hex is not { Length: 6 } || !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return null;
        return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }


    // Picks the header video: the wide 16:9 artwork first (the hero is landscape), then any videoArtwork.
    private static Uri? FindVideoUrl(JsonElement element)
    {
        return FindVideoUnder(element, "wideVideoArtwork") ?? FindVideoUnder(element, "videoArtwork");
    }

    private static Uri? FindVideoUnder(JsonElement element, string key)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(key, out var video) && video.ValueKind == JsonValueKind.Object)
            {
                var found = FindPlayableString(video);
                if (found is not null) return found;
            }

            foreach (var property in element.EnumerateObject())
            {
                var nested = FindVideoUnder(property.Value, key);
                if (nested is not null) return nested;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var nested = FindVideoUnder(item, key);
                if (nested is not null) return nested;
            }
        }

        return null;
    }

    // Reads an HLS master playlist and returns the highest-bitrate variant. H.264 is preferred over HEVC
    // because it decodes on every Windows machine. Returns null if the playlist can't be read or parsed.
    private static async Task<Uri?> ResolveBestVariantAsync(Uri master)
    {
        var text = await SendStringAsync(master).ConfigureAwait(false);
        if (text is null) return null;

        Uri? best = null;
        long bestScore = -1;
        string? pendingInfo = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal))
            {
                pendingInfo = line;
                continue;
            }
            if (pendingInfo is null || line.Length == 0 || line.StartsWith('#')) continue;

            var bandwidth = Regex.Match(pendingInfo, @"(?<![A-Z-])BANDWIDTH=(\d+)");
            var codecs = Regex.Match(pendingInfo, @"CODECS=""([^""]+)""");
            pendingInfo = null;
            if (!bandwidth.Success || !Uri.TryCreate(master, line, out var uri)) continue;

            var score = long.Parse(bandwidth.Groups[1].Value);
            if (codecs.Success && codecs.Groups[1].Value.StartsWith("avc1", StringComparison.OrdinalIgnoreCase)) score += 1L << 40;
            if (score > bestScore)
            {
                bestScore = score;
                best = uri;
            }
        }

        return best;
    }

    private static Uri? FindPlayableString(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var text = element.GetString();
            if (text is { Length: > 0 } && (text.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) || text.Contains(".mp4", StringComparison.OrdinalIgnoreCase)) &&
                Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            {
                return uri;
            }
            return null;
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var found = FindPlayableString(property.Value);
                if (found is not null) return found;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = FindPlayableString(item);
                if (found is not null) return found;
            }
        }

        return null;
    }

    private static async Task<Uri?> FindImageUrlAsync(string artistName, ArtistArtKind kind)
    {
        var term = Uri.EscapeDataString(artistName);
        var search = await GetJsonAsync($"https://itunes.apple.com/search?term={term}&entity=musicArtist&limit=5").ConfigureAwait(false);
        if (search is null || !search.Value.TryGetProperty("results", out var results)) return null;

        foreach (var artist in results.EnumerateArray())
        {
            if (!artist.TryGetProperty("artistName", out var name) ||
                !string.Equals(name.GetString(), artistName, StringComparison.OrdinalIgnoreCase)) continue;
            if (!artist.TryGetProperty("artistLinkUrl", out var link) && !artist.TryGetProperty("artistViewUrl", out link)) continue;
            if (link.GetString() is not { Length: > 0 } pageUrl) continue;

            var image = await FindArtistImageAsync(pageUrl, kind).ConfigureAwait(false);
            if (image is not null) return image;
        }

        return null;
    }

    private static async Task<Uri?> FindArtistImageAsync(string pageUrl, ArtistArtKind kind)
    {
        var html = await SendStringAsync(new Uri(pageUrl)).ConfigureAwait(false);
        if (html is null) return null;

        var match = Regex.Match(html, @"<script type=""application/json"" id=""serialized-server-data"">(.*?)</script>", RegexOptions.Singleline);
        if (!match.Success) return null;

        using var document = JsonDocument.Parse(match.Groups[1].Value);
        return kind == ArtistArtKind.Logo
            ? BuildUri(FindArtworkTemplate(document.RootElement, "artistLogo"), 1600, 600, "bb", "png")
            : BuildUri(FindArtworkTemplate(document.RootElement, "circleArtwork"), 1050, 1050, "cc", "jpg");
    }

    private static Uri? BuildUri(string? template, int width, int height, string crop, string format)
    {
        if (template is null) return null;

        return new Uri(template.Replace("{w}", width.ToString(), StringComparison.Ordinal)
                               .Replace("{h}", height.ToString(), StringComparison.Ordinal)
                               .Replace("{c}", crop, StringComparison.Ordinal)
                               .Replace("{f}", format, StringComparison.Ordinal));
    }

    private static string? FindArtworkTemplate(JsonElement element, string key)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(key, out var artwork) &&
                artwork.ValueKind == JsonValueKind.Object &&
                artwork.TryGetProperty("dictionary", out var dictionary) &&
                dictionary.TryGetProperty("url", out var url) &&
                url.GetString() is { Length: > 0 } template)
            {
                return template;
            }

            foreach (var property in element.EnumerateObject())
            {
                var found = FindArtworkTemplate(property.Value, key);
                if (found is not null) return found;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = FindArtworkTemplate(item, key);
                if (found is not null) return found;
            }
        }

        return null;
    }

    private static async Task<JsonElement?> GetJsonAsync(string url)
    {
        var bytes = await SendAsync(new Uri(url)).ConfigureAwait(false);
        if (bytes is null) return null;

        using var document = JsonDocument.Parse(bytes);
        return document.RootElement.Clone();
    }

    private static async Task<string?> SendStringAsync(Uri url)
    {
        var bytes = await SendAsync(url).ConfigureAwait(false);
        return bytes is null ? null : Encoding.UTF8.GetString(bytes);
    }

    private static async Task<byte[]?> SendAsync(Uri url)
    {
        if (!NetworkStatus.HasInternetAccess()) return null;
        await Concurrency.WaitAsync().ConfigureAwait(false);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            return await response.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or ObjectDisposedException or TaskCanceledException or OperationCanceledException)
        {
            // A dropped, torn-down or timed-out connection just means no artwork for this request.
            return null;
        }
        finally
        {
            Concurrency.Release();
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate })
        {
            Timeout = TimeSpan.FromSeconds(8),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }

    private static string CreateCacheKey(string artistName, ArtistArtKind kind)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"apple-music-{kind}:" + artistName.ToLowerInvariant()));
        return Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }
}
