using System;
using System.Linq;
using System.Text.Json;

namespace Rise.App.Player;

/// <summary>
/// Turns YouTube oEmbed metadata into a clean title and artist so it can be matched against Apple Music.
/// </summary>
public static class YouTubeTrackParser
{
    private static readonly string[] NoiseMarkers =
    [
        "official video", "official music video", "official audio", "official lyric video", "lyric video",
        "lyrics", "audio", "visualizer", "visualiser", "music video", "hd", "4k", "remaster", "remastered",
        "mv", "video"
    ];

    private static readonly char[] BracketPairs = ['(', '['];

    public static (string Title, string Artist, string? ThumbnailUrl) ParseOEmbed(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var title = ReadString(root, "title") ?? "";
            var author = ReadString(root, "author_name") ?? "";
            var thumbnail = ReadString(root, "thumbnail_url");
            var (cleanTitle, cleanArtist) = Normalize(title, author);
            return (cleanTitle, cleanArtist, thumbnail);
        }
        catch (JsonException)
        {
            return ("", "", null);
        }
    }

    public static (string Title, string Artist) Normalize(string title, string author)
    {
        var artist = CleanArtist(author);
        var cleanTitle = CleanTitle(title);
        // Many uploads name the video "Artist - Song". Move the artist out when the artist is not already known.
        var separator = cleanTitle.IndexOf(" - ", StringComparison.Ordinal);
        if (separator > 0)
        {
            var prefix = cleanTitle[..separator].Trim();
            var suffix = cleanTitle[(separator + 3)..].Trim();
            if (string.IsNullOrWhiteSpace(artist) || YouTubeAlbumMatcher.Key(prefix) == YouTubeAlbumMatcher.Key(artist) ||
                artist.Contains(prefix, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(prefix)) artist = prefix;
                if (!string.IsNullOrWhiteSpace(suffix)) cleanTitle = suffix;
            }
        }
        return (cleanTitle.Trim(), artist.Trim());
    }

    internal static string CleanArtist(string author)
    {
        var trimmed = author.Trim();
        foreach (var suffix in new[] { " - Topic", " - Official", " Official" })
        {
            if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return trimmed[..^suffix.Length].Trim();
        }
        return trimmed;
    }

    internal static string CleanTitle(string title)
    {
        var result = title.Trim();
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var open in BracketPairs)
            {
                var close = open == '(' ? ')' : ']';
                var start = result.LastIndexOf(open);
                if (start <= 0) continue;
                var end = result.IndexOf(close, start + 1);
                if (end < 0) continue;
                var inside = result[(start + 1)..end];
                if (NoiseMarkers.Any(marker => inside.Contains(marker, StringComparison.OrdinalIgnoreCase)))
                {
                    result = (result[..start] + result[(end + 1)..]).Trim();
                    changed = true;
                }
            }
        }
        return result;
    }

    private static string? ReadString(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
