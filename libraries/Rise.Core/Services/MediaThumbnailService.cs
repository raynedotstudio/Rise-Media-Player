using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;

namespace Screenbox.Core.Services;

/// <summary>
/// Extracts embedded cover art with TagLib# and caches it under the app data folder.
/// </summary>
public sealed class MediaThumbnailService : IMediaThumbnailService
{
    private static readonly string[] CoverFileNames = ["cover", "folder", "albumart", "album", "front"];

    private readonly string _cacheFolder;

    public MediaThumbnailService() : this(CorePaths.ArtworkCacheFolder)
    {
    }

    public MediaThumbnailService(string cacheFolder)
    {
        _cacheFolder = cacheFolder;
    }

    public Task<Uri?> GetArtworkUriAsync(
        IMediaSource source,
        uint requestedSize = 300,
        CancellationToken cancellationToken = default)
    {
        if (source is not IFileMediaSource fileSource)
        {
            return Task.FromResult<Uri?>(null);
        }

        return Task.Run(() => GetArtworkUri(fileSource.Path, cancellationToken), cancellationToken);
    }

    private Uri? GetArtworkUri(string mediaPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(mediaPath)) return null;

        string cacheKey = CreateCacheKey(mediaPath);
        string cachedPath = Path.Combine(_cacheFolder, cacheKey + ".img");

        try
        {
            if (File.Exists(cachedPath))
            {
                return new Uri(cachedPath);
            }

            byte[]? artwork = ReadEmbeddedArtwork(mediaPath);
            if (artwork is null)
            {
                artwork = ReadSiblingArtwork(mediaPath);
            }

            if (artwork is null || artwork.Length == 0)
            {
                return null;
            }

            Directory.CreateDirectory(_cacheFolder);
            string tempPath = cachedPath + ".tmp";
            File.WriteAllBytes(tempPath, artwork);
            File.Move(tempPath, cachedPath, overwrite: true);
            return new Uri(cachedPath);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[]? ReadEmbeddedArtwork(string mediaPath)
    {
        try
        {
            using TagLib.File tagFile = TagLib.File.Create(mediaPath);
            TagLib.IPicture? picture = tagFile.Tag.Pictures.FirstOrDefault(p => p.Data.Count > 0);
            return picture?.Data.Data;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[]? ReadSiblingArtwork(string mediaPath)
    {
        string? directory = Path.GetDirectoryName(mediaPath);
        if (string.IsNullOrEmpty(directory)) return null;

        foreach (string name in CoverFileNames)
        {
            foreach (string extension in new[] { ".jpg", ".jpeg", ".png", ".bmp", ".webp" })
            {
                string candidate = Path.Combine(directory, name + extension);
                if (File.Exists(candidate))
                {
                    try
                    {
                        return File.ReadAllBytes(candidate);
                    }
                    catch (Exception)
                    {
                        return null;
                    }
                }
            }
        }

        return null;
    }

    private static string CreateCacheKey(string mediaPath)
    {
        DateTime lastWrite = File.GetLastWriteTimeUtc(mediaPath);
        string raw = $"{mediaPath}|{lastWrite.Ticks}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }
}
