using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Rise.App.Player;

/// <summary>
/// Reads Spotify track, album and playlist links, then enriches the tracks with Apple Music
/// metadata and high-resolution artwork so playback uses the same look as an Apple Music link.
/// </summary>
internal static class SpotifyResolver
{
    internal static async Task<MusicCollection> ResolveAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!SpotifyLinkParser.TryParseUrl(url, out var link))
            return MusicCollection.Failure("This is not a recognised Spotify track, album, artist or playlist link.");

        try
        {
            var html = await StreamingHttp.GetStringAsync(new Uri(SpotifyLinkParser.EmbedUrl(link)), 1024 * 1024, cancellationToken).ConfigureAwait(false);
            var tracks = SpotifyLinkParser.ParseEmbedHtml(html);
            if (tracks.Count == 0 && link.Kind == SpotifyLinkKind.Track)
            {
                var fallback = await ReadOEmbedTrackAsync(url, cancellationToken).ConfigureAwait(false);
                if (fallback is not null) tracks = new[] { fallback };
            }
            if (tracks.Count == 0)
                return MusicCollection.Failure("Spotify returned no readable tracks for this link.");

            var enriched = await EnrichWithAppleAsync(tracks, cancellationToken).ConfigureAwait(false);
            return MusicCollection.Success(enriched);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return MusicCollection.Failure("Couldn't reach Spotify to read this link.");
        }
    }

    private static async Task<MusicTrack?> ReadOEmbedTrackAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            var endpoint = new Uri($"https://open.spotify.com/oembed?url={Uri.EscapeDataString(url)}");
            var json = await StreamingHttp.GetStringAsync(endpoint, 128 * 1024, cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var title = root.TryGetProperty("title", out var titleValue) ? titleValue.GetString() ?? "" : "";
            var thumbnail = root.TryGetProperty("thumbnail_url", out var thumb) ? thumb.GetString() : null;
            return string.IsNullOrWhiteSpace(title) ? null : new MusicTrack(title.Trim(), "", "", thumbnail, null, TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task<IReadOnlyList<MusicTrack>> EnrichWithAppleAsync(IReadOnlyList<MusicTrack> tracks, CancellationToken cancellationToken)
    {
        if (tracks.Count == 1)
        {
            var track = tracks[0];
            var apple = await AppleMusicResolver.FindTrackAsync(track.Title, track.Artist, cancellationToken).ConfigureAwait(false);
            return new[] { Merge(track, apple) };
        }

        var artist = tracks[0].Artist;
        var album = tracks[0].Album;
        if (!string.IsNullOrWhiteSpace(album))
        {
            var appleTracks = await AppleMusicResolver.SearchAlbumAsync(artist, album, cancellationToken).ConfigureAwait(false);
            var byTitle = appleTracks
                .GroupBy(track => YouTubeAlbumMatcher.Key(track.Title), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            return tracks.Select(track =>
                byTitle.TryGetValue(YouTubeAlbumMatcher.Key(track.Title), out var apple) ? Merge(track, apple) : track).ToArray();
        }

        // Playlists have no album to look up in one request, so resolve a bounded number in parallel.
        using var throttle = new SemaphoreSlim(8, 8);
        var tasks = tracks.Take(25).Select(async track =>
        {
            await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
            try { return Merge(track, await AppleMusicResolver.FindTrackAsync(track.Title, track.Artist, cancellationToken).ConfigureAwait(false)); }
            finally { throttle.Release(); }
        });
        var enriched = await Task.WhenAll(tasks).ConfigureAwait(false);
        if (tracks.Count <= 25) return enriched;
        return enriched.Concat(tracks.Skip(25)).ToArray();
    }

    private static MusicTrack Merge(MusicTrack source, MusicTrack? apple)
    {
        if (apple is null) return source;
        return new MusicTrack(
            string.IsNullOrWhiteSpace(apple.Title) ? source.Title : apple.Title,
            string.IsNullOrWhiteSpace(apple.Artist) ? source.Artist : apple.Artist,
            string.IsNullOrWhiteSpace(apple.Album) ? source.Album : apple.Album,
            apple.ArtworkUrl ?? source.ArtworkUrl,
            source.PreviewUrl ?? apple.PreviewUrl,
            apple.Duration > TimeSpan.Zero ? apple.Duration : source.Duration);
    }
}
