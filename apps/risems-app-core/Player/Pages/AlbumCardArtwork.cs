using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Rise.App.Player.Services;

namespace Rise.App.Player;

// Loads album covers the way Screenbox does: embedded art, then a sibling cover file, cached to disk and returned as a URI.
internal static class AlbumCardArtwork
{
    private static readonly string[] CoverFileNames = ["cover", "folder", "albumart", "album", "front"];
    private static readonly string[] CoverExtensions = [".jpg", ".jpeg", ".png", ".bmp", ".webp"];

    private static readonly string CacheFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RiseMediaPlayer",
        "artwork");

    private static readonly Dictionary<string, Task<Uri?>> Cache = new();

    internal static void ClearMemory()
    {
        lock (Cache) Cache.Clear();
    }

    public static Task<Uri?> LoadAsync(LibraryHubEntry album)
    {
        var key = album.Title + "\u001f" + album.Paths.Count;
        lock (Cache)
        {
            if (!Cache.TryGetValue(key, out var task))
            {
                var paths = album.Paths;
                task = Task.Run(() => FindFirstArtUri(paths));
                Cache[key] = task;
            }
            return task;
        }
    }

    // Art for a single song, used by list rows. Shares the on-disk cache with album covers.
    public static Task<Uri?> LoadForPathAsync(string mediaPath) => Task.Run(() => GetArtworkUri(mediaPath));

    private static Uri? FindFirstArtUri(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            var uri = GetArtworkUri(path);
            if (uri is not null) return uri;
        }
        return null;
    }

    private static Uri? GetArtworkUri(string mediaPath)
    {
        if (!File.Exists(mediaPath)) return null;

        try
        {
            var caching = PlayerSettings.LoadCacheAlbumArt();
            var folder = ArtworkCache.FolderFor(CacheFolder, caching);
            var cachedPath = Path.Combine(folder, CreateCacheKey(mediaPath) + ".img");
            if (File.Exists(cachedPath)) return new Uri(cachedPath);

            var artwork = ReadEmbeddedArtwork(mediaPath) ?? ReadSiblingArtwork(mediaPath);
            if (artwork is null || artwork.Length == 0) return null;

            Directory.CreateDirectory(folder);
            var tempPath = cachedPath + ".tmp";
            File.WriteAllBytes(tempPath, artwork);
            File.Move(tempPath, cachedPath, overwrite: true);
            return new Uri(cachedPath);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return null;
        }
    }

    private static byte[]? ReadEmbeddedArtwork(string mediaPath)
    {
        try
        {
            using var file = TagLib.File.Create(mediaPath);
            var picture = file.Tag.Pictures.FirstOrDefault(p => p.Data.Count > 0);
            return picture?.Data.Data;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[]? ReadSiblingArtwork(string mediaPath)
    {
        var directory = Path.GetDirectoryName(mediaPath);
        if (string.IsNullOrEmpty(directory)) return null;

        foreach (var name in CoverFileNames)
        {
            foreach (var extension in CoverExtensions)
            {
                var candidate = Path.Combine(directory, name + extension);
                if (File.Exists(candidate)) return File.ReadAllBytes(candidate);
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
