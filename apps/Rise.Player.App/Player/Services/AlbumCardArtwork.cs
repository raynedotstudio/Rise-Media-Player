using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Rise.App.Player.Services;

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

    // Keyed on the album's first track path, so two albums that share a title and track count do not share art.
    public static Task<Uri?> LoadAsync(LibraryHubEntry album, bool cacheToDisk)
    {
        var key = album.Paths[0];
        lock (Cache)
        {
            if (!Cache.TryGetValue(key, out var task))
            {
                var paths = album.Paths;
                task = Task.Run(() => FindFirstArtUri(paths, cacheToDisk));
                Cache[key] = task;
            }
            return task;
        }
    }

    // Art for a single song, used by list rows. Shares the on-disk cache with album covers.
    public static Task<Uri?> LoadForPathAsync(string mediaPath, bool cacheToDisk) => Task.Run(() => GetArtworkUri(mediaPath, cacheToDisk));

    private static Uri? FindFirstArtUri(IReadOnlyList<string> paths, bool cacheToDisk)
    {
        foreach (var path in paths)
        {
            var uri = GetArtworkUri(path, cacheToDisk);
            if (uri is not null) return uri;
        }
        return null;
    }

    private static Uri? GetArtworkUri(string mediaPath, bool cacheToDisk)
    {
        if (!File.Exists(mediaPath)) return null;

        try
        {
            var folder = ArtworkCache.FolderFor(CacheFolder, cacheToDisk);
            var cachedPath = Path.Combine(folder, ArtworkCache.MediaFileKey(mediaPath) + ".img");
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
    }
