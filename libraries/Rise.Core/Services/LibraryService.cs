using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Enums;
using Screenbox.Core.Factories;
using Screenbox.Core.Helpers;
using Screenbox.Core.Models;
using Screenbox.Core.ViewModels;

namespace Screenbox.Core.Services;

/// <summary>
/// Stateless service for library management operations, backed by <see cref="System.IO"/>.
/// </summary>
public sealed class LibraryService : ILibraryService
{
    private const int BatchSize = 50;

    private readonly ISourceMetadataService _sourceMetadataService;
    private readonly IDatabaseService _databaseService;
    private readonly MediaViewModelFactory _mediaFactory;
    private readonly ILogger<LibraryService> _logger;

    public LibraryService(
        ISourceMetadataService sourceMetadataService,
        IDatabaseService databaseService,
        MediaViewModelFactory mediaFactory,
        ILogger<LibraryService> logger)
    {
        _sourceMetadataService = sourceMetadataService;
        _databaseService = databaseService;
        _mediaFactory = mediaFactory;
        _logger = logger;
    }

    public async Task<MusicLibrary> FetchMusicAsync(
        IReadOnlyList<string> folders,
        bool useCache,
        CancellationToken cancellationToken,
        IProgress<MusicLibrary>? progress = null)
    {
        var albumFactory = new AlbumViewModelFactory();
        var artistFactory = new ArtistViewModelFactory();
        List<MediaViewModel> songs = new();
        bool hasCache = false;

        if (useCache)
        {
            RawCacheLoadResultDto cacheResult = await LoadRawCacheAsync(MediaPlaybackType.Music, cancellationToken);
            if (cacheResult.Records.Count > 0 && !AreLibraryPathsChanged(cacheResult.FolderPaths, folders))
            {
                songs = CreateSongsFromRawRecords(cacheResult.Records);
                hasCache = songs.Count > 0;
            }
        }

        if (hasCache)
        {
            foreach (MediaViewModel song in songs)
            {
                song.IsFromLibrary = true;
                AddSongToCollections(song, albumFactory, artistFactory);
            }
        }
        else
        {
            songs = new List<MediaViewModel>();
            await BatchFetchAsync(
                folders,
                MediaPlaybackType.Music,
                songs,
                cancellationToken,
                () =>
                {
                    // Associations are built after all songs are known so partial snapshots stay consistent.
                    foreach (MediaViewModel song in songs)
                    {
                        song.IsFromLibrary = true;
                        AddSongToCollections(song, albumFactory, artistFactory);
                    }
                },
                progress is null ? null : () => progress.Report(BuildMusicSnapshot(songs, albumFactory, artistFactory)));

            await CacheSongsAsync(folders, songs, cancellationToken);
        }

        return new MusicLibrary(
            songs,
            albumFactory.Albums,
            artistFactory.Artists,
            ExtractGenres(songs),
            albumFactory.UnknownAlbum,
            artistFactory.UnknownArtist);
    }

    public async Task<VideosLibrary> FetchVideosAsync(
        IReadOnlyList<string> folders,
        bool useCache,
        CancellationToken cancellationToken,
        IProgress<VideosLibrary>? progress = null)
    {
        List<MediaViewModel> videos = new();
        bool hasCache = false;

        if (useCache)
        {
            RawCacheLoadResultDto cacheResult = await LoadRawCacheAsync(MediaPlaybackType.Video, cancellationToken);
            if (cacheResult.Records.Count > 0 && !AreLibraryPathsChanged(cacheResult.FolderPaths, folders))
            {
                videos = CreateVideosFromRawRecords(cacheResult.Records);
                hasCache = videos.Count > 0;
            }
        }

        if (hasCache)
        {
            foreach (MediaViewModel video in videos)
            {
                video.IsFromLibrary = true;
            }
        }
        else
        {
            videos = new List<MediaViewModel>();
            await BatchFetchAsync(
                folders,
                MediaPlaybackType.Video,
                videos,
                cancellationToken,
                null,
                progress is null ? null : () => progress.Report(new VideosLibrary(new List<MediaViewModel>(videos))));

            await CacheVideosAsync(folders, videos, cancellationToken);
        }

        return new VideosLibrary(videos);
    }

    private async Task BatchFetchAsync(
        IReadOnlyList<string> folders,
        MediaPlaybackType mediaType,
        List<MediaViewModel> target,
        CancellationToken cancellationToken,
        Action? onProgress,
        Action? reportSnapshot)
    {
        DateTime lastReport = DateTime.MinValue;

        foreach (string folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;

            foreach (string file in EnumerateMediaFiles(folder, mediaType))
            {
                cancellationToken.ThrowIfCancellationRequested();
                MediaViewModel media = _mediaFactory.Create(file);
                media.IsFromLibrary = true;
                target.Add(media);

                if (target.Count % BatchSize == 0)
                {
                    await LoadDetailsAsync(target, target.Count - BatchSize, cancellationToken);
                    onProgress?.Invoke();
                    if (reportSnapshot != null && (DateTime.UtcNow - lastReport).TotalSeconds >= 5)
                    {
                        reportSnapshot();
                        lastReport = DateTime.UtcNow;
                    }
                }
            }
        }

        await LoadDetailsAsync(target, target.Count - target.Count % BatchSize, cancellationToken);
        onProgress?.Invoke();

        target.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
    }

    private async Task LoadDetailsAsync(List<MediaViewModel> items, int startIndex, CancellationToken cancellationToken)
    {
        if (startIndex < 0) startIndex = 0;
        if (startIndex >= items.Count) return;

        var pending = new List<Task>(items.Count - startIndex);
        for (int i = startIndex; i < items.Count; i++)
        {
            pending.Add(items[i].LoadDetailsAsync(_sourceMetadataService, cancellationToken));
        }

        await Task.WhenAll(pending);
    }

    private static IEnumerable<string> EnumerateMediaFiles(string folder, MediaPlaybackType mediaType)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System | FileAttributes.Hidden,
        };

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(folder, "*", options);
        }
        catch (Exception)
        {
            yield break;
        }

        foreach (string file in files)
        {
            if (FilesHelpers.GetMediaTypeForPath(file) == mediaType)
            {
                yield return file;
            }
        }
    }

    private static void AddSongToCollections(
        MediaViewModel song,
        AlbumViewModelFactory albumFactory,
        ArtistViewModelFactory artistFactory)
    {
        albumFactory.AddSong(song);
        artistFactory.AddSong(song);
        song.Album = albumFactory.SongsToAlbums[song];
        song.Artists = artistFactory.SongsToArtists[song].ToArray();
        song.Album.UpdateProperties();
    }

    private async Task<RawCacheLoadResultDto> LoadRawCacheAsync(MediaPlaybackType mediaType, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return await _databaseService.LoadLibraryCacheAsync(mediaType);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to load the library cache from the database.");
            return new RawCacheLoadResultDto();
        }
    }

    private List<MediaViewModel> CreateSongsFromRawRecords(List<RawMediaRecordDto> records)
    {
        var result = new List<MediaViewModel>(records.Count);
        foreach (RawMediaRecordDto record in records)
        {
            try
            {
                MediaViewModel media = _mediaFactory.Create(record.Path);
                media.IsFromLibrary = true;
                if (!media.DetailsLoaded)
                {
                    if (!string.IsNullOrEmpty(record.Title))
                        media.Name = record.Title;

                    media.MediaInfo = new MediaInfo(new MusicInfo
                    {
                        Title = record.Title,
                        Artist = record.Artist,
                        Album = record.Album,
                        AlbumArtist = record.AlbumArtist,
                        Composers = record.Composers,
                        Genre = record.Genre,
                        TrackNumber = record.TrackNumber,
                        Year = record.Year,
                        Duration = record.Duration,
                        Bitrate = record.Bitrate,
                    });
                }

                if (record.DateAdded != default)
                {
                    media.DateAdded = record.DateAdded.ToLocalTime();
                }

                result.Add(media);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to create a music item for '{FileName}'.", Path.GetFileName(record.Path));
            }
        }

        return result;
    }

    private List<MediaViewModel> CreateVideosFromRawRecords(List<RawMediaRecordDto> records)
    {
        var result = new List<MediaViewModel>(records.Count);
        foreach (RawMediaRecordDto record in records)
        {
            try
            {
                MediaViewModel media = _mediaFactory.Create(record.Path);
                media.IsFromLibrary = true;
                if (!media.DetailsLoaded)
                {
                    if (!string.IsNullOrEmpty(record.Title))
                        media.Name = record.Title;

                    media.MediaInfo = new MediaInfo(new VideoInfo
                    {
                        Title = record.Title,
                        Subtitle = record.Subtitle,
                        Producers = record.Producers,
                        Writers = record.Writers,
                        Year = record.Year,
                        Duration = record.Duration,
                        Width = record.Width,
                        Height = record.Height,
                        Bitrate = record.VideoBitrate,
                    });
                }

                if (record.DateAdded != default)
                {
                    media.DateAdded = record.DateAdded.ToLocalTime();
                }

                result.Add(media);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to create a video item for '{FileName}'.", Path.GetFileName(record.Path));
            }
        }

        return result;
    }

    private async Task CacheSongsAsync(
        IReadOnlyList<string> folders,
        List<MediaViewModel> songs,
        CancellationToken cancellationToken)
    {
        var snapshot = songs.Select(s => new MusicCacheRecordDto
        {
            Path = s.Location,
            Title = s.Name,
            DateAdded = s.DateAdded,
            Duration = s.MediaInfo.MusicProperties.Duration,
            Year = s.MediaInfo.MusicProperties.Year,
            Artist = s.MediaInfo.MusicProperties.Artist,
            Album = s.MediaInfo.MusicProperties.Album,
            AlbumArtist = s.MediaInfo.MusicProperties.AlbumArtist,
            Composers = s.MediaInfo.MusicProperties.Composers,
            Genre = s.MediaInfo.MusicProperties.Genre,
            TrackNumber = s.MediaInfo.MusicProperties.TrackNumber,
            Bitrate = s.MediaInfo.MusicProperties.Bitrate,
        }).ToList();

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await _databaseService.SaveMusicCacheAsync(folders.ToList(), snapshot);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogError(e, "Failed to write the music library cache to the database.");
        }
    }

    private async Task CacheVideosAsync(
        IReadOnlyList<string> folders,
        List<MediaViewModel> videos,
        CancellationToken cancellationToken)
    {
        var snapshot = videos.Select(v => new VideoCacheRecordDto
        {
            Path = v.Location,
            Title = v.Name,
            DateAdded = v.DateAdded,
            Duration = v.MediaInfo.VideoProperties.Duration,
            Year = v.MediaInfo.VideoProperties.Year,
            Subtitle = v.MediaInfo.VideoProperties.Subtitle,
            Producers = v.MediaInfo.VideoProperties.Producers,
            Writers = v.MediaInfo.VideoProperties.Writers,
            Width = v.MediaInfo.VideoProperties.Width,
            Height = v.MediaInfo.VideoProperties.Height,
            VideoBitrate = v.MediaInfo.VideoProperties.Bitrate,
        }).ToList();

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await _databaseService.SaveVideoCacheAsync(folders.ToList(), snapshot);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogError(e, "Failed to write the video library cache to the database.");
        }
    }

    private static MusicLibrary BuildMusicSnapshot(
        List<MediaViewModel> songs,
        AlbumViewModelFactory albumFactory,
        ArtistViewModelFactory artistFactory)
    {
        return new MusicLibrary(
            new List<MediaViewModel>(songs),
            new Dictionary<string, AlbumViewModel>(albumFactory.Albums),
            new Dictionary<string, ArtistViewModel>(artistFactory.Artists),
            ExtractGenres(songs),
            albumFactory.UnknownAlbum,
            artistFactory.UnknownArtist);
    }

    private static IReadOnlyList<string> ExtractGenres(IEnumerable<MediaViewModel> songs)
    {
        return songs
            .SelectMany(s => GenreHelpers.SplitGenres(s.MediaInfo.MusicProperties.Genre))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g, StringComparer.CurrentCulture)
            .ToList();
    }

    private static bool AreLibraryPathsChanged(IReadOnlyCollection<string> cachedFolderPaths, IReadOnlyList<string> folders)
    {
        if (cachedFolderPaths.Count != folders.Count) return true;
        return cachedFolderPaths.Any(cachedPath => !folders.Contains(cachedPath, StringComparer.OrdinalIgnoreCase));
    }
}
