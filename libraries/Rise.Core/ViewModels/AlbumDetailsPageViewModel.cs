using Screenbox.Core.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Screenbox.Core.Helpers;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

public sealed partial class AlbumDetailsPageViewModel : ObservableRecipient
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Year))]
    [NotifyPropertyChangedFor(nameof(SongsCount))]
    [NotifyPropertyChangedFor(nameof(TotalDuration))]
    public partial AlbumViewModel? Source { get; set; }

    [ObservableProperty]
    public partial MediaViewModel? ContextMedia { get; set; }

    public uint? Year => Source?.Year;

    public int SongsCount => Source?.RelatedSongs.Count ?? 0;

    public TimeSpan TotalDuration => Source != null ? GetTotalDuration(Source.RelatedSongs) : TimeSpan.Zero;

    public ObservableCollection<MediaViewModel> SortedItems { get; }

    private readonly IMediaThumbnailService _thumbnailService;

    public AlbumDetailsPageViewModel(IMediaThumbnailService thumbnailService)
    {
        _thumbnailService = thumbnailService;
        SortedItems = new ObservableCollection<MediaViewModel>();
    }

    public void OnNavigatedTo(object? parameter)
    {
        Source = parameter switch
        {
            NavigationMetadata { Parameter: AlbumViewModel source } => source,
            AlbumViewModel source => source,
            _ => throw new ArgumentException("Navigation parameter is not an album")
        };
    }

    async partial void OnSourceChanged(AlbumViewModel? value)
    {
        if (value == null)
        {
            SortedItems.Clear();
            return;
        }

        value.UpdateProperties();

        var sorted = value.RelatedSongs.OrderBy(m =>
                m.MediaInfo.MusicProperties.TrackNumber != 0
                    ? m.MediaInfo.MusicProperties.TrackNumber
                    : uint.MaxValue)
            .ThenBy(m => m.Name, StringComparer.CurrentCulture);

        SortedItems.Clear();
        foreach (MediaViewModel media in sorted)
        {
            SortedItems.Add(media);
        }

        if (value.AlbumArt == null)
        {
            await value.LoadAlbumArtAsync(_thumbnailService);
        }
    }

    private static TimeSpan GetTotalDuration(IEnumerable<MediaViewModel> items)
    {
        TimeSpan duration = TimeSpan.Zero;
        foreach (MediaViewModel item in items)
        {
            duration += item.Duration;
        }

        return duration;
    }
}
