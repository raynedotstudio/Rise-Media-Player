using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Threading.Tasks;

namespace Rise.App.Player;

/// <summary>
/// Holds display metadata for remote tracks by their queue path, and caches their artwork for the session.
/// </summary>
internal static class RemoteTrackRegistry
{
    private static readonly ConcurrentDictionary<string, RemoteTrackInfo> Tracks = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte[]> Artwork = new(StringComparer.Ordinal);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    internal static void Register(string path, RemoteTrackInfo info) => Tracks[path] = info;

    internal static bool TryGet(string path, out RemoteTrackInfo info) => Tracks.TryGetValue(path, out info!);

    internal static byte[]? GetCachedArtwork(string path) =>
        Tracks.TryGetValue(path, out var info) && info.ArtworkUrl is not null && Artwork.TryGetValue(info.ArtworkUrl, out var data)
            ? data
            : null;

    internal static async Task<byte[]?> GetArtworkAsync(string path)
    {
        if (!Tracks.TryGetValue(path, out var info) || info.ArtworkUrl is null) return null;
        if (Artwork.TryGetValue(info.ArtworkUrl, out var cached)) return cached;

        try
        {
            var data = await Http.GetByteArrayAsync(info.ArtworkUrl).ConfigureAwait(false);
            Artwork[info.ArtworkUrl] = data;
            return data;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }
}
