using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media.Imaging;
using Screenbox.Core.Enums;
using Screenbox.Core.Helpers;
using Screenbox.Core.MediaSources;
using Screenbox.Core.Models;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

/// <summary>
/// Represents a media item in the library browser. This view model carries metadata only;
/// the app no longer contains media playback functionality.
/// </summary>
public sealed partial class MediaViewModel : ObservableRecipient
{
    public string Location => Source.Location;

    public IMediaSource Source { get; }

    public bool IsFromLibrary { get; set; }

    public bool DetailsLoaded { get; private set; }

    public ArtistViewModel? MainArtist => Artists.FirstOrDefault();

    public DateTimeOffset DateAdded { get; set; }

    public MediaPlaybackType MediaType => MediaInfo.MediaType;

    public TimeSpan Duration => MediaInfo.MusicProperties.Duration > TimeSpan.Zero
        ? MediaInfo.MusicProperties.Duration
        : MediaInfo.VideoProperties.Duration;

    public string TrackNumberText =>
        MediaInfo.MusicProperties.TrackNumber > 0 ? MediaInfo.MusicProperties.TrackNumber.ToString() : string.Empty;

    public BitmapImage? Thumbnail
    {
        get
        {
            if (_thumbnailRef == null) return null;
            return _thumbnailRef.TryGetTarget(out BitmapImage? image) ? image : null;
        }
        set
        {
            if (_thumbnailRef == null && value == null) return;
            if ((_thumbnailRef?.TryGetTarget(out BitmapImage? image) ?? false) && image == value) return;
            SetProperty(ref _thumbnailRef, value == null ? null : new WeakReference<BitmapImage>(value));
        }
    }

    [ObservableProperty] public partial string Name { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsAvailable { get; set; } = true;
    [ObservableProperty] public partial AlbumViewModel? Album { get; set; }
    [ObservableProperty] public partial string Caption { get; set; } = string.Empty;
    [ObservableProperty] public partial string AltCaption { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrackNumberText))]
    [NotifyPropertyChangedFor(nameof(Duration))]
    [NotifyPropertyChangedFor(nameof(MediaType))]
    public partial MediaInfo MediaInfo { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MainArtist))]
    public partial ArtistViewModel[] Artists { get; set; }

    private WeakReference<BitmapImage>? _thumbnailRef;

    public MediaViewModel(IMediaSource source, MediaInfo? mediaInfo = null)
    {
        Source = source;
        DateAdded = DateTimeOffset.Now;
        Name = source.Name;
        MediaInfo = mediaInfo ?? new MediaInfo(source.MediaType);
        Artists = Array.Empty<ArtistViewModel>();
        AltCaption = source.Name;
    }

    partial void OnMediaInfoChanged(MediaInfo value)
    {
        UpdateCaptions();
    }

    public override string ToString()
    {
        return $"{Name}; {Caption}";
    }

    public void UpdateSource(string path)
    {
        AltCaption = System.IO.Path.GetFileName(path);
    }

    /// <summary>
    /// Loads media metadata from <see cref="Source"/> using <paramref name="metadataService"/> and updates <see cref="MediaInfo"/>.
    /// </summary>
    public async Task LoadDetailsAsync(ISourceMetadataService metadataService, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadataService);
        DetailsLoaded = true;

        if (await metadataService.GetMediaInfoAsync(Source, cancellationToken) is { } parsedInfo)
        {
            ApplyMediaInfo(parsedInfo);
        }
    }

    private void ApplyMediaInfo(MediaInfo parsedInfo)
    {
        if (MediaType != MediaPlaybackType.Unknown)
        {
            parsedInfo.MediaType = MediaType;
        }
        else if (Source.MediaType != MediaPlaybackType.Unknown)
        {
            parsedInfo.MediaType = Source.MediaType;
        }

        MediaInfo = MediaInfo.MergeSelective(parsedInfo);
    }

    /// <summary>
    /// Loads the UI thumbnail for this media item using <paramref name="thumbnailService"/>.
    /// </summary>
    public async Task LoadThumbnailAsync(IMediaThumbnailService thumbnailService, CancellationToken cancellationToken = default)
    {
        if (Thumbnail is not null) return;

        if (await thumbnailService.GetArtworkUriAsync(Source, cancellationToken: cancellationToken) is { } artworkUri)
        {
            Thumbnail = new BitmapImage(artworkUri)
            {
                DecodePixelType = DecodePixelType.Logical,
                DecodePixelHeight = 300
            };
        }
    }

    private void UpdateCaptions()
    {
        string title = MediaType switch
        {
            MediaPlaybackType.Video => MediaInfo.VideoProperties.Title,
            _ => !string.IsNullOrEmpty(MediaInfo.MusicProperties.Title)
                ? MediaInfo.MusicProperties.Title
                : MediaInfo.VideoProperties.Title
        };

        if (!string.IsNullOrEmpty(title))
        {
            Name = title;
        }

        if (Duration > TimeSpan.Zero)
        {
            Caption = Humanizer.ToDuration(Duration);
        }

        MusicInfo musicProperties = MediaInfo.MusicProperties;
        if (!string.IsNullOrEmpty(musicProperties.Artist))
        {
            Caption = musicProperties.Artist;
            AltCaption = string.IsNullOrEmpty(musicProperties.Album)
                ? musicProperties.Artist
                : $"{musicProperties.Artist} – {musicProperties.Album}";
        }
        else if (!string.IsNullOrEmpty(musicProperties.Album))
        {
            AltCaption = musicProperties.Album;
        }

        if (Name == AltCaption)
        {
            AltCaption = string.Empty;
        }
    }
}
