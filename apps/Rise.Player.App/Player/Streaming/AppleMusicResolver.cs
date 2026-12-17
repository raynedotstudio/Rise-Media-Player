using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Rise.App.Player;

/// <summary>
/// Resolves Apple Music song and album links to the 30-second AAC previews published by the iTunes Lookup API,
/// and looks up Apple Music metadata/artwork for tracks found on other services.
/// Apple Music itself is DRM-protected, so previews are the only directly playable audio.
/// </summary>
internal static class AppleMusicResolver
{
    private const string LookupEndpoint = "https://itunes.apple.com/lookup";
    private const string SearchEndpoint = "https://itunes.apple.com/search";

    private readonly record struct CachedTrack(MusicTrack? Value);

    private static readonly ConcurrentDictionary<string, MusicTrack[]> LookupCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, CachedTrack> TrackSearchCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, MusicTrack[]> AlbumSearchCache = new(StringComparer.Ordinal);

    internal static async Task<AppleMusicResolution> ResolveAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!AppleMusicLinkParser.TryGetLookupId(url, out var lookupId))
            return AppleMusicResolution.Failure("Couldn't find a song, album or artist ID in this Apple Music link.");

        if (LookupCache.TryGetValue(lookupId, out var cached))
            return AppleMusicResolution.Success(cached);

        try
        {
            var storefront = StorefrontFor(url);
            // limit=200 expands albums and artist pages into their full track lists instead of a single result.
            var uri = new Uri($"{LookupEndpoint}?id={lookupId}&entity=song&limit=200&country={storefront}");
            var json = await StreamingHttp.GetStringAsync(uri, 2 * 1024 * 1024, cancellationToken).ConfigureAwait(false);
            var tracks = AppleMusicLinkParser.ParseTracks(json);
            if (tracks.Count == 0)
                return AppleMusicResolution.Failure("Apple Music returned no playable tracks for this link.");
            var array = tracks.ToArray();
            LookupCache[lookupId] = array;
            return AppleMusicResolution.Success(array);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return AppleMusicResolution.Failure("Couldn't reach Apple Music to look up this link.");
        }
    }

    // Finds the Apple Music song that best matches a stream's title and artist. Null when there is no match.
    internal static async Task<MusicTrack?> FindTrackAsync(string title, string artist, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var key = $"{artist.Trim()}\n{title.Trim()}".ToLowerInvariant();
        if (TrackSearchCache.TryGetValue(key, out var cached)) return cached.Value;

        var term = Uri.EscapeDataString($"{artist} {title}".Trim());
        try
        {
            var uri = new Uri($"{SearchEndpoint}?term={term}&entity=song&limit=8&country=us");
            var json = await StreamingHttp.GetStringAsync(uri, 1024 * 1024, cancellationToken).ConfigureAwait(false);
            var match = AppleMusicLinkParser.FindBestMatch(AppleMusicLinkParser.ParseTracks(json), title, artist);
            TrackSearchCache[key] = new CachedTrack(match);
            return match;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // Returns the Apple songs of an album in one request, so an album link's tracks share metadata and artwork.
    internal static async Task<IReadOnlyList<MusicTrack>> SearchAlbumAsync(string artist, string album, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(album)) return Array.Empty<MusicTrack>();
        var key = $"{artist.Trim()}\n{album.Trim()}".ToLowerInvariant();
        if (AlbumSearchCache.TryGetValue(key, out var cached)) return cached;

        var term = Uri.EscapeDataString($"{artist} {album}".Trim());
        try
        {
            var uri = new Uri($"{SearchEndpoint}?term={term}&entity=song&limit=50&country=us");
            var json = await StreamingHttp.GetStringAsync(uri, 2 * 1024 * 1024, cancellationToken).ConfigureAwait(false);
            var tracks = AppleMusicLinkParser.ParseTracks(json).ToArray();
            var albumKey = YouTubeAlbumMatcher.Key(YouTubeAlbumMatcher.StripEdition(album));
            var sameAlbum = tracks.Where(track => albumKey.Length == 0 ||
                YouTubeAlbumMatcher.Key(YouTubeAlbumMatcher.StripEdition(track.Album)) == albumKey).ToArray();
            var result = sameAlbum.Length > 0 ? sameAlbum : tracks;
            AlbumSearchCache[key] = result;
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return Array.Empty<MusicTrack>();
        }
    }

    private static string StorefrontFor(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "us";
        var first = uri.AbsolutePath.Trim('/').Split('/', 2)[0];
        return first.Length == 2 && first.All(char.IsLetter) ? first.ToLowerInvariant() : "us";
    }
}

internal readonly record struct AppleMusicResolution(IReadOnlyList<MusicTrack> Tracks, string? Error)
{
    internal static AppleMusicResolution Success(IReadOnlyList<MusicTrack> tracks) => new(tracks, null);

    internal static AppleMusicResolution Failure(string error) => new(Array.Empty<MusicTrack>(), error);
}
