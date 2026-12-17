using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Rise.App.Player;

/// <summary>
/// A track from an Apple Music link. PreviewUrl is the 30-second preview, kept as a fallback when no YouTube match is found.
/// </summary>
public sealed record AppleMusicTrack(string Title, string Artist, string Album, string? ArtworkUrl, string? PreviewUrl, TimeSpan Duration);

/// <summary>
/// Pure parsing for Apple Music links and iTunes Lookup responses. No I/O, so it can be unit tested.
/// </summary>
public static class AppleMusicLinkParser
{
    public static bool IsAppleMusicUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Host.Equals("music.apple.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the iTunes lookup ID for a link. A track link (<c>?i=</c>) takes priority;
    /// otherwise the trailing numeric path segment is used, which is the album ID.
    /// </summary>
    public static bool TryGetLookupId(string url, out string lookupId)
    {
        lookupId = string.Empty;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        var trackId = uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(pair => pair.Length == 2 && pair[0] == "i")
            .Select(pair => pair[1])
            .FirstOrDefault();
        if (IsDigits(trackId))
        {
            lookupId = trackId!;
            return true;
        }

        var lastSegment = uri.AbsolutePath.TrimEnd('/').Split('/').LastOrDefault();
        if (IsDigits(lastSegment))
        {
            lookupId = lastSegment!;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Reads the tracks in an iTunes Lookup response. Tracks without a title or artist are skipped.
    /// </summary>
    public static IReadOnlyList<AppleMusicTrack> ParseTracks(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("results", out var results))
            return Array.Empty<AppleMusicTrack>();

        var tracks = new List<AppleMusicTrack>();
        foreach (var item in results.EnumerateArray())
        {
            if (!IsTrack(item)) continue;
            var title = ReadString(item, "trackName");
            var artist = ReadString(item, "artistName");
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist)) continue;

            tracks.Add(new AppleMusicTrack(
                title,
                artist,
                ReadString(item, "collectionName") ?? string.Empty,
                LargerArtwork(ReadString(item, "artworkUrl100")),
                ReadString(item, "previewUrl"),
                ReadDuration(item)));
        }
        return tracks;
    }

    /// <summary>
    /// True when an Apple track has the same title and artist as a stream, ignoring case and surrounding spaces.
    /// </summary>
    public static bool IsSameSong(AppleMusicTrack track, string title, string artist) =>
        track.Title.Trim().Equals(title.Trim(), StringComparison.OrdinalIgnoreCase)
        && track.Artist.Trim().Equals(artist.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Builds the YouTube search text used to find a playable version of a track.
    /// </summary>
    public static string BuildSearchQuery(AppleMusicTrack track) => $"{track.Artist} - {track.Title}";

    // iTunes serves artwork at any size by changing the dimension in the URL. 600px suits the player's album art.
    internal static string? LargerArtwork(string? artworkUrl) =>
        artworkUrl is null ? null : artworkUrl.Replace("100x100bb", "600x600bb", StringComparison.Ordinal);

    private static bool IsTrack(JsonElement item) =>
        item.TryGetProperty("wrapperType", out var type) && type.GetString() == "track";

    private static string? ReadString(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static TimeSpan ReadDuration(JsonElement item) =>
        item.TryGetProperty("trackTimeMillis", out var value) && value.TryGetDouble(out var millis)
            ? TimeSpan.FromMilliseconds(millis)
            : TimeSpan.Zero;

    private static bool IsDigits(string? value) =>
        !string.IsNullOrEmpty(value) && value.All(char.IsDigit);
}
