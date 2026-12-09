using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Screenbox.Core;
using Screenbox.Core.Enums;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class PropertyViewModel : ObservableObject
{
    public IReadOnlyList<MediaMetadata> MediaProperties { get; private set; } = Array.Empty<MediaMetadata>();

    public IReadOnlyList<MediaMetadata> VideoProperties { get; private set; } = Array.Empty<MediaMetadata>();

    public IReadOnlyList<MediaMetadata> AudioProperties { get; private set; } = Array.Empty<MediaMetadata>();

    public IReadOnlyList<MediaMetadata> FileProperties { get; private set; } = Array.Empty<MediaMetadata>();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenFileLocationCommand))]
    public partial bool CanNavigateToFile { get; set; }

    private readonly IFilesService _filesService;
    private readonly ISourceMetadataService _sourceMetadataService;
    private string? _mediaFilePath;
    private Uri? _mediaUri;

    public PropertyViewModel(
        IFilesService filesService,
        ISourceMetadataService sourceMetadataService)
    {
        _filesService = filesService;
        _sourceMetadataService = sourceMetadataService;
    }

    /// <summary>
    /// Loads media metadata on demand for the specified <paramref name="media"/> item
    /// and refreshes the property collections.
    /// </summary>
    public async Task LoadPropertiesAsync(MediaViewModel media)
    {
        if (!media.DetailsLoaded)
        {
            await media.LoadDetailsAsync(_sourceMetadataService);
        }

        UpdateProperties(media);
    }

    /// <summary>
    /// Populates the property collections with metadata keys and values from the given <paramref name="media"/> item.
    /// </summary>
    public void UpdateProperties(MediaViewModel media)
    {
        List<MediaMetadata> mediaEntries = new();
        List<MediaMetadata> videoEntries = new();
        List<MediaMetadata> audioEntries = new();
        List<MediaMetadata> fileEntries = new();

        switch (media.MediaType)
        {
            case MediaPlaybackType.Video:
                mediaEntries.Add(new MediaMetadata(MediaProperty.Title, string.IsNullOrEmpty(media.MediaInfo.VideoProperties.Title)
                    ? media.Name
                    : media.MediaInfo.VideoProperties.Title));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Subtitle, media.MediaInfo.VideoProperties.Subtitle));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Year, media.MediaInfo.VideoProperties.Year > 0
                    ? media.MediaInfo.VideoProperties.Year.ToString()
                    : string.Empty));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Producers, media.MediaInfo.VideoProperties.Producers));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Writers, media.MediaInfo.VideoProperties.Writers));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Length, Humanizer.ToDuration(media.MediaInfo.VideoProperties.Duration)));

                if (media.MediaInfo.VideoProperties.Width > 0 && media.MediaInfo.VideoProperties.Height > 0)
                {
                    videoEntries.Add(new MediaMetadata(MediaProperty.Resolution,
                        $"{media.MediaInfo.VideoProperties.Width}×{media.MediaInfo.VideoProperties.Height}"));
                }

                if (media.MediaInfo.VideoProperties.Bitrate > 0)
                {
                    videoEntries.Add(new MediaMetadata(MediaProperty.BitRate, $"{media.MediaInfo.VideoProperties.Bitrate / 1000} kbps"));
                }

                break;

            case MediaPlaybackType.Music:
                mediaEntries.Add(new MediaMetadata(MediaProperty.Title, media.MediaInfo.MusicProperties.Title));
                mediaEntries.Add(new MediaMetadata(MediaProperty.ContributingArtists, media.MediaInfo.MusicProperties.Artist));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Album, media.MediaInfo.MusicProperties.Album));
                mediaEntries.Add(new MediaMetadata(MediaProperty.AlbumArtist, media.MediaInfo.MusicProperties.AlbumArtist));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Composers, media.MediaInfo.MusicProperties.Composers));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Genre, media.MediaInfo.MusicProperties.Genre));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Track, media.MediaInfo.MusicProperties.TrackNumber.ToString()));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Year, media.MediaInfo.MusicProperties.Year > 0
                    ? media.MediaInfo.MusicProperties.Year.ToString()
                    : string.Empty));
                mediaEntries.Add(new MediaMetadata(MediaProperty.Length, Humanizer.ToDuration(media.MediaInfo.MusicProperties.Duration)));

                if (media.MediaInfo.MusicProperties.Bitrate > 0)
                {
                    audioEntries.Add(new MediaMetadata(MediaProperty.BitRate, $"{media.MediaInfo.MusicProperties.Bitrate / 1000} kbps"));
                }

                break;
        }

        switch (media.Source)
        {
            case IFileMediaSource fileSource:
                _mediaFilePath = fileSource.Path;
                _mediaUri = null;
                CanNavigateToFile = File.Exists(fileSource.Path);
                fileEntries.Add(new MediaMetadata(MediaProperty.FileType, fileSource.FileType));
                fileEntries.Add(new MediaMetadata(MediaProperty.Size, BytesToHumanReadable((long)media.MediaInfo.Size)));
                fileEntries.Add(new MediaMetadata(MediaProperty.LastModified, media.MediaInfo.DateModified.ToString()));
                break;
            case IUriMediaSource uriSource:
                _mediaFilePath = null;
                _mediaUri = uriSource.Uri;
                CanNavigateToFile = uriSource.Uri.IsFile;
                break;
        }

        MediaProperties = mediaEntries;
        VideoProperties = videoEntries;
        AudioProperties = audioEntries;
        FileProperties = fileEntries;
    }

    [RelayCommand(CanExecute = nameof(CanNavigateToFile))]
    private void OpenFileLocation()
    {
        if (!string.IsNullOrEmpty(_mediaFilePath))
            _filesService.OpenFileLocationAsync(_mediaFilePath);
        else if (_mediaUri != null)
            _filesService.OpenFileLocationAsync(_mediaUri.LocalPath);
    }

    // https://stackoverflow.com/a/11124118
    private static string BytesToHumanReadable(long byteCount)
    {
        long absCount = byteCount < 0 ? -byteCount : byteCount;
        string suffix;
        double readable;
        if (absCount >= 0x1000000000000000)
        {
            suffix = "EB";
            readable = byteCount >> 50;
        }
        else if (absCount >= 0x4000000000000)
        {
            suffix = "PB";
            readable = byteCount >> 40;
        }
        else if (absCount >= 0x10000000000)
        {
            suffix = "TB";
            readable = byteCount >> 30;
        }
        else if (absCount >= 0x40000000)
        {
            suffix = "GB";
            readable = byteCount >> 20;
        }
        else if (absCount >= 0x100000)
        {
            suffix = "MB";
            readable = byteCount >> 10;
        }
        else if (absCount >= 0x400)
        {
            suffix = "KB";
            readable = byteCount;
        }
        else
        {
            return byteCount.ToString("0 B");
        }

        readable = readable / 1024;
        return readable.ToString("0.## ") + suffix;
    }
}
