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
using Windows.UI;
using Rise.App.Player.Services;

namespace Rise.App.Player;

internal enum ArtistArtKind
{
    Photo,
    Logo
}

// Hero media for an artist page: a streamed header video and/or Apple's background colour.
internal sealed record ArtistHeroMedia(Uri? Video, Color? BackgroundColor, Color? TextColor);

internal sealed record MusicVideoItem(string Title, string Album, uint TrackNumber, TimeSpan Duration, string Stream, string? ArtworkUrl);

// Apple's palette for one artwork: the background colour and the matching primary text colour.
internal sealed record ArtistPalette(Color Background, Color? Text);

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

    public static async Task<Uri?> LoadAsync(string artistName, ArtistArtKind kind)
    {
        if (!PlayerSettings.LoadInternetArtistArt() || string.IsNullOrWhiteSpace(artistName))
        {
            return null;
        }

        var name = artistName.Trim();
        var key = kind + ":" + name.ToLowerInvariant();
        Task<Uri?> task;
        lock (Cache)
        {
            if (!Cache.TryGetValue(key, out task))
            {
                task = FetchAsync(name, kind);
                Cache[key] = task;
            }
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

    private static async Task<Uri?> FetchAsync(string artistName, ArtistArtKind kind)
    {
        try
        {
            var folder = ArtworkCache.FolderFor(CacheFolder, PlayerSettings.LoadCacheArtistArt());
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
    internal static async Task<ArtistHeroMedia?> LoadHeroMediaAsync(string artistName)
    {
        if (!PlayerSettings.LoadInternetArtistArt() || string.IsNullOrWhiteSpace(artistName)) return null;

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
            var master = PlayerSettings.LoadAnimatedArt() ? FindVideoUrl(document.RootElement) : null;
            var video = master is null ? null : await ResolveBestVariantAsync(master).ConfigureAwait(false) ?? master;
            var palette = FindPalette(document.RootElement);
            if (video is not null || palette is not null) return new ArtistHeroMedia(video, palette?.Background, palette?.Text);
        }

        return null;
    }

    // Apple's music videos for an artist, ordered by album then track number so they follow the album order.
    // Apple only supplies 30-second previews, so each track becomes a YouTube search that yt-dlp resolves to the full video when played.
    internal static async Task<IReadOnlyList<MusicVideoItem>> LoadMusicVideosAsync(string artistName)
    {
        if (!PlayerSettings.LoadInternetArtistArt() || !PlayerSettings.LoadArtistMusicVideos() || string.IsNullOrWhiteSpace(artistName)) return Array.Empty<MusicVideoItem>();

        var term = Uri.EscapeDataString(artistName.Trim());
        var search = await GetJsonAsync($"https://itunes.apple.com/search?term={term}&entity=musicVideo&attribute=artistTerm&limit=50").ConfigureAwait(false);
        if (search is null || !search.Value.TryGetProperty("results", out var results)) return Array.Empty<MusicVideoItem>();

        var videos = new List<MusicVideoItem>();
        foreach (var video in results.EnumerateArray())
        {
            if (!video.TryGetProperty("artistName", out var artist) ||
                !string.Equals(artist.GetString(), artistName.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (!video.TryGetProperty("trackName", out var title) || title.GetString() is not { Length: > 0 } trackName) continue;
            var album = video.TryGetProperty("collectionName", out var collection) ? collection.GetString() ?? string.Empty : string.Empty;
            var trackNumber = video.TryGetProperty("trackNumber", out var number) && number.TryGetUInt32(out var parsed) ? parsed : 0u;
            var artwork = video.TryGetProperty("artworkUrl100", out var art) ? art.GetString() : null;
            var duration = video.TryGetProperty("trackTimeMillis", out var millis) && millis.TryGetInt64(out var ms)
                ? TimeSpan.FromMilliseconds(ms)
                : TimeSpan.Zero;

            var query = $"{artistName.Trim()} {trackName} official video";
            videos.Add(new MusicVideoItem(trackName, album, trackNumber, duration, MediaSource.YtdlSearch(query), artwork));
        }

        // Videos with no album sort after albums; within an album, track number decides the order.
        return videos
            .OrderBy(v => string.IsNullOrEmpty(v.Album) ? 1 : 0)
            .ThenBy(v => v.Album, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(v => v.TrackNumber)
            .ThenBy(v => v.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    // Streams Apple's animated album art for an album. The album page is found through the iTunes search,
    // then its embedded data is read for the same video artwork key used by artist pages. Returns null when none exists.
    internal static async Task<Uri?> LoadAlbumHeroVideoAsync(string albumTitle, string artistName)
    {
        if (!PlayerSettings.LoadInternetArtistArt() || !PlayerSettings.LoadAnimatedArt() || string.IsNullOrWhiteSpace(albumTitle)) return null;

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
            var master = FindVideoUrl(document.RootElement);
            if (master is null) continue;
            return await ResolveBestVariantAsync(master).ConfigureAwait(false) ?? master;
        }

        return null;
    }

    // Prefers the wide video preview frame palette (matches the header video), then colorBackdropArtwork.
    private static ArtistPalette? FindPalette(JsonElement element)
    {
        var palette = FindPaletteUnder(element, "wideVideoArtwork") ?? FindPaletteUnder(element, "colorBackdropArtwork");
        if (palette is null) return null;

        // Text colours can sit in a different frame from the chosen background, so search the whole header.
        var candidates = new List<Color>();
        CollectTextColors(element, candidates);
        var text = PickText(palette.Background, candidates) ?? FallbackText(palette.Background);
        return palette with { Text = text };
    }

    // Near-white on dark backgrounds, near-black on light ones.
    private static Color FallbackText(Color background)
    {
        return IsDarkBackground(background) ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 0, 0, 0);
    }

    private static bool IsDarkBackground(Color background) => RelativeLuminance(background) < 0.4;

    // Takes the readable candidate on the opposite side of the background's brightness, highest contrast first.
    private static Color? PickText(Color background, IReadOnlyList<Color> candidates)
    {
        var darkBackground = IsDarkBackground(background);
        var backgroundLuminance = RelativeLuminance(background);
        Color? best = null;
        var bestRatio = 3.0;
        foreach (var candidate in candidates)
        {
            var lighter = RelativeLuminance(candidate) > backgroundLuminance;
            if (lighter != darkBackground) continue;
            var ratio = ContrastRatio(background, candidate);
            if (ratio >= bestRatio)
            {
                bestRatio = ratio;
                best = candidate;
            }
        }
        return best;
    }

    // Reads the first bgColor (and its textColor1) beneath the named artwork key.
    private static ArtistPalette? FindPaletteUnder(JsonElement element, string key)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(key, out var artwork) && artwork.ValueKind == JsonValueKind.Object)
            {
                var palette = FindPaletteIn(artwork);
                if (palette is not null) return palette;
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

    // Finds the first bgColor beneath the element. The text colour is the Apple text colour with the best contrast
    // against that background, because textColor1 is not always paired with the same frame's background.
    private static ArtistPalette? FindPaletteIn(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("bgColor", out var bg) &&
                ParseHex(bg.GetString()) is { } background)
            {
                return new ArtistPalette(background, null);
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

    // Gathers textColor1 to textColor4 from the element and any nested frames.
    private static void CollectTextColors(JsonElement element, List<Color> colours)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in new[] { "textColor1", "textColor2", "textColor3", "textColor4" })
            {
                if (element.TryGetProperty(key, out var value) && ParseHex(value.GetString()) is { } colour) colours.Add(colour);
            }
            foreach (var property in element.EnumerateObject()) CollectTextColors(property.Value, colours);
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) CollectTextColors(item, colours);
        }
    }

    // Parses Apple's 6-digit hex colour (no #).
    private static Color? ParseHex(string? hex)
    {
        if (hex is not { Length: 6 } || !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return null;
        return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    // Returns the candidate with the highest contrast against the background, or null when none reaches 4.5:1.
    private static Color? BestContrast(Color background, IReadOnlyList<Color> candidates)
    {
        Color? best = null;
        double bestRatio = 4.5;
        foreach (var candidate in candidates)
        {
            var ratio = ContrastRatio(background, candidate);
            if (ratio >= bestRatio)
            {
                bestRatio = ratio;
                best = candidate;
            }
        }
        return best;
    }

    private static double ContrastRatio(Color a, Color b)
    {
        var la = RelativeLuminance(a);
        var lb = RelativeLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double RelativeLuminance(Color c)
    {
        static double Linear(byte channel)
        {
            var v = channel / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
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
