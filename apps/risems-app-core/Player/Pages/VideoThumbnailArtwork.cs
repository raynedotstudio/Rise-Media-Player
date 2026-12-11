using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Rise.App.Player.Services;

namespace Rise.App.Player;

// Gets video thumbnails from the Windows thumbnail provider, cached to disk and returned as a URI.
internal static class VideoThumbnailArtwork
{
    private static readonly string CacheFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RiseMediaPlayer",
        "thumbnails");

    private static readonly Dictionary<string, Task<Uri?>> Cache = new();

    // The thumbnail provider is not safe to query in parallel from many realised cards at once.
    private static readonly SemaphoreSlim ThumbnailGate = new(1, 1);

    internal static void ClearMemory()
    {
        lock (Cache) Cache.Clear();
    }

    public static Task<Uri?> LoadAsync(LibraryHubEntry video)
    {
        var path = video.Paths.Count > 0 ? video.Paths[0] : null;
        if (path is null) return Task.FromResult<Uri?>(null);

        lock (Cache)
        {
            if (!Cache.TryGetValue(path, out var task))
            {
                task = GetThumbnailUriAsync(path);
                Cache[path] = task;
            }
            return task;
        }
    }

    private static async Task<Uri?> GetThumbnailUriAsync(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;

            var caching = PlayerSettings.LoadCacheVideoThumbnails();
            var folder = ArtworkCache.FolderFor(CacheFolder, caching);
            var cachedPath = Path.Combine(folder, CreateCacheKey(path) + ".img");
            if (File.Exists(cachedPath)) return new Uri(cachedPath);

            var file = await StorageFile.GetFileFromPathAsync(path);
            byte[]? buffer;
            await ThumbnailGate.WaitAsync();
            try
            {
                buffer = await TryReadThumbnailAsync(file);
            }
            finally
            {
                ThumbnailGate.Release();
            }
            if (buffer is null) return null;

            Directory.CreateDirectory(folder);
            var tempPath = cachedPath + ".tmp";
            await File.WriteAllBytesAsync(tempPath, buffer);
            File.Move(tempPath, cachedPath, overwrite: true);
            return new Uri(cachedPath);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return null;
        }
    }

    // The thumbnail provider can return E_PENDING (0x8000000A) while it is still generating, so retry a few times.
    private static async Task<byte[]?> TryReadThumbnailAsync(StorageFile file)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.VideosView, 256, ThumbnailOptions.UseCurrentScale);
                if (thumbnail is null || thumbnail.Size == 0 || thumbnail.Type != ThumbnailType.Image) return null;

                var buffer = new byte[thumbnail.Size];
                using var stream = thumbnail.AsStreamForRead();
                var read = 0;
                while (read < buffer.Length)
                {
                    var n = await stream.ReadAsync(buffer.AsMemory(read));
                    if (n == 0) break;
                    read += n;
                }
                return buffer;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                if (attempt == 4) return null;
                await Task.Delay(500 * (attempt + 1));
            }
        }
        return null;
    }

    private static string CreateCacheKey(string mediaPath)
    {
        var lastWrite = File.GetLastWriteTimeUtc(mediaPath);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{mediaPath}|{lastWrite.Ticks}"));
        return Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }
}
