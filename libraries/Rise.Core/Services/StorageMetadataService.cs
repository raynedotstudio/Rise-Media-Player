using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;

namespace Screenbox.Core.Services;

/// <summary>
/// Reads media metadata from local files using TagLib#, replacing the WinRT
/// <c>Windows.Storage.FileProperties</c> APIs used by the original UWP app.
/// </summary>
public sealed class StorageMetadataService : ISourceMetadataService
{
    public Task<MediaInfo?> GetMediaInfoAsync(IMediaSource source, CancellationToken cancellationToken = default)
    {
        if (source is not IFileMediaSource fileSource)
        {
            return Task.FromResult<MediaInfo?>(null);
        }

        return Task.Run(() => ReadMediaInfo(fileSource, cancellationToken), cancellationToken);
    }

    public async Task<(string? Artist, TimeSpan Duration)> GetSummaryPropertiesAsync(
        IMediaSource source,
        CancellationToken cancellationToken = default)
    {
        MediaInfo? info = await GetMediaInfoAsync(source, cancellationToken);
        if (info is null) return (null, TimeSpan.Zero);

        return info.MediaType == MediaPlaybackType.Music
            ? (info.MusicProperties.Artist, info.MusicProperties.Duration)
            : (null, info.VideoProperties.Duration);
    }

    private static MediaInfo? ReadMediaInfo(IFileMediaSource source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string path = source.Path;
        if (!File.Exists(path)) return null;

        var fileInfo = new FileInfo(path);
        MediaPlaybackType mediaType = source.MediaType != MediaPlaybackType.Unknown
            ? source.MediaType
            : FilesHelpers.GetMediaTypeForPath(path);

        try
        {
            using TagLib.File tagFile = TagLib.File.Create(path);
            cancellationToken.ThrowIfCancellationRequested();

            return mediaType == MediaPlaybackType.Music
                ? CreateMusicInfo(path, fileInfo, tagFile)
                : CreateVideoInfo(path, fileInfo, tagFile);
        }
        catch (Exception)
        {
            // TagLib cannot parse every container or codec. Fall back to basic file information.
            return CreateFallbackInfo(path, fileInfo, mediaType);
        }
    }

    private static MediaInfo CreateMusicInfo(string path, FileInfo fileInfo, TagLib.File tagFile)
    {
        TagLib.Tag tag = tagFile.Tag;
        TagLib.Properties properties = tagFile.Properties;

        string title = FirstNonEmpty(tag.Title, Path.GetFileNameWithoutExtension(path));
        string artist = FirstNonEmpty(tag.FirstPerformer, tag.FirstAlbumArtist, tag.FirstComposer);
        string albumArtist = FirstNonEmpty(tag.FirstAlbumArtist, tag.FirstPerformer);

        var info = new MediaInfo(MediaPlaybackType.Music, title, tag.Year, properties.Duration)
        {
            Size = (ulong)Math.Max(0, fileInfo.Length),
            DateModified = fileInfo.LastWriteTime,
        };

        MusicInfo music = info.MusicProperties;
        music.Title = title;
        music.Artist = artist;
        music.Album = tag.Album ?? string.Empty;
        music.AlbumArtist = albumArtist;
        music.Composers = string.Join("; ", tag.Composers.Where(c => !string.IsNullOrWhiteSpace(c)));
        music.Genre = string.Join("; ", tag.Genres.Where(g => !string.IsNullOrWhiteSpace(g)));
        music.TrackNumber = tag.Track;
        music.Year = tag.Year;
        music.Duration = properties.Duration;
        music.Bitrate = (uint)Math.Max(0, properties.AudioBitrate);

        return info;
    }

    private static MediaInfo CreateVideoInfo(string path, FileInfo fileInfo, TagLib.File tagFile)
    {
        TagLib.Tag tag = tagFile.Tag;
        TagLib.Properties properties = tagFile.Properties;

        string title = FirstNonEmpty(tag.Title, Path.GetFileNameWithoutExtension(path));
        var info = new MediaInfo(MediaPlaybackType.Video, title, tag.Year, properties.Duration)
        {
            Size = (ulong)Math.Max(0, fileInfo.Length),
            DateModified = fileInfo.LastWriteTime,
        };

        VideoInfo video = info.VideoProperties;
        video.Title = title;
        video.Duration = properties.Duration;
        video.Year = tag.Year;

        if (properties.Codecs.OfType<TagLib.IVideoCodec>().FirstOrDefault() is { } videoCodec)
        {
            video.Width = (uint)Math.Max(0, videoCodec.VideoWidth);
            video.Height = (uint)Math.Max(0, videoCodec.VideoHeight);
        }

        return info;
    }

    private static MediaInfo CreateFallbackInfo(string path, FileInfo fileInfo, MediaPlaybackType mediaType)
    {
        string title = Path.GetFileNameWithoutExtension(path);
        var info = new MediaInfo(mediaType, title)
        {
            Size = (ulong)Math.Max(0, fileInfo.Length),
            DateModified = fileInfo.LastWriteTime,
        };

        if (mediaType == MediaPlaybackType.Music)
        {
            info.MusicProperties.Title = title;
        }
        else
        {
            info.VideoProperties.Title = title;
        }

        return info;
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (string? value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return string.Empty;
    }
}
