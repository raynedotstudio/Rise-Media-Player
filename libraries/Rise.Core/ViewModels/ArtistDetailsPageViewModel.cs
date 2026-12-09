using Screenbox.Core.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.WinUI;
using Screenbox.Core.Contexts;
using Screenbox.Core.Helpers;
using Screenbox.Core.Services;

namespace Screenbox.Core.ViewModels;

/// <summary>
/// Represents the view model for the artist details page.
/// </summary>
public sealed partial class ArtistDetailsPageViewModel : ObservableRecipient
{
    public ObservableCollection<ObservableAlbumMediaGroup> GroupedAlbums { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalDuration))]
    [NotifyPropertyChangedFor(nameof(SongsCount))]
    public partial ArtistViewModel? Source { get; set; }

    [ObservableProperty]
    public partial MediaViewModel? ContextMedia { get; set; }

    public TimeSpan TotalDuration => Source != null ? GetTotalDuration(Source.RelatedSongs) : TimeSpan.Zero;

    public int SongsCount => Source?.RelatedSongs.Count ?? 0;

    private readonly LibraryContext _libraryContext;
    private readonly IMediaThumbnailService _thumbnailService;

    public ArtistDetailsPageViewModel(LibraryContext libraryContext, IMediaThumbnailService thumbnailService)
    {
        _libraryContext = libraryContext;
        _thumbnailService = thumbnailService;
    }

    public void OnNavigatedTo(object? parameter)
    {
        Source = parameter switch
        {
            NavigationMetadata { Parameter: ArtistViewModel source } => source,
            ArtistViewModel source => source,
            _ => throw new ArgumentException("Navigation parameter is not an artist")
        };
    }

    async partial void OnSourceChanged(ArtistViewModel? value)
    {
        if (value is null)
        {
            GroupedAlbums.Clear();
            return;
        }

        List<IGrouping<AlbumViewModel, MediaViewModel>> albumGroups = value.RelatedSongs
            .OrderBy(m => m.MediaInfo.MusicProperties.TrackNumber)
            .ThenBy(m => m.Name, StringComparer.CurrentCulture)
            .GroupBy(m => m.Album ?? _libraryContext.Music.UnknownAlbum)
            .OrderByDescending(g => g.Key?.Year ?? 0)
            .ToList();

        GroupedAlbums.SyncObservableGroups(albumGroups, (key, items)
            => items as ObservableAlbumMediaGroup ?? new ObservableAlbumMediaGroup(key, items));

        IEnumerable<Task> loadingTasks = albumGroups
            .Where(g => g.Key is { AlbumArt: null })
            .Select(g => g.Key?.LoadAlbumArtAsync(_thumbnailService))
            .OfType<Task>();
        await Task.WhenAll(loadingTasks);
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
