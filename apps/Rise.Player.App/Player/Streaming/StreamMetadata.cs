using System.Threading.Tasks;

namespace Rise.App.Player;

/// <summary>
/// Supplies title, artist, album and cover for streamed tracks. Apple Music is the preferred source; yt-dlp fills in what Apple lacks.
/// </summary>
internal static class StreamMetadata
{
    internal static async Task<RemoteTrackInfo?> ResolveAsync(string url)
    {
        var fallback = MediaSource.IsYouTube(url) ? await YtDlp.MusicMetadataAsync(url) : null;
        if (fallback is null) return null;

        var apple = await AppleMusicResolver.FindTrackAsync(fallback.Title, fallback.Artist);
        if (apple is null) return fallback;

        return new RemoteTrackInfo(apple.Title, apple.Artist, apple.Album, apple.ArtworkUrl ?? fallback.ArtworkUrl);
    }
}
