using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Screenbox.Core.Factories;
using Screenbox.Core.Services;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Screenbox.Core.ViewModels;

public sealed partial class AlbumViewModel : ObservableRecipient
{
    public string Name { get; }

    public string AlbumKey => AlbumViewModelFactory.GetAlbumKey(Name, _albumArtist);

    [ObservableProperty] public partial string ArtistName { get; private set; }
    [ObservableProperty] public partial BitmapImage? AlbumArt { get; private set; }

    public uint? Year
    {
        get => _year;
        set
        {
            if (value > 0)
            {
                _year = value;
            }
        }
    }

    public DateTimeOffset DateAdded { get; set; }

    public ObservableCollection<MediaViewModel> RelatedSongs { get; }

    public IReadOnlyList<MediaViewModel> OrderedSongs => GetSortedSongs(RelatedSongs);

    public bool HasSongs => RelatedSongs.Count > 0;

    private readonly string _albumArtist;
    private uint? _year;

    public AlbumViewModel() : this(string.Empty, string.Empty) { }

    public AlbumViewModel(string album, string albumArtist)
    {
        Name = album;
        _albumArtist = albumArtist;
        ArtistName = albumArtist;
        RelatedSongs = new ObservableCollection<MediaViewModel>();
        RelatedSongs.CollectionChanged += RelatedSongsOnCollectionChanged;
    }

    /// <summary>
    /// Loads the album's UI cover thumbnail from only its first track so large albums do not decode thumbnails for all songs.
    /// </summary>
    public async Task LoadAlbumArtAsync(IMediaThumbnailService thumbnailService, CancellationToken cancellationToken = default)
    {
        if (RelatedSongs.Count > 0)
        {
            await RelatedSongs[0].LoadThumbnailAsync(thumbnailService, cancellationToken);
            UpdateProperties();
        }
    }

    private void RelatedSongsOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateProperties();
        OnPropertyChanged(nameof(HasSongs));
    }

    public void UpdateProperties()
    {
        if (RelatedSongs.Count == 0)
        {
            AlbumArt = null;
            ArtistName = _albumArtist;
            return;
        }

        MediaViewModel first = RelatedSongs[0];
        AlbumArt = first.Thumbnail;
        ArtistName = !string.IsNullOrEmpty(_albumArtist)
            ? _albumArtist
            : first.MainArtist?.Name ?? first.MediaInfo.MusicProperties.Artist ?? string.Empty;
    }

    private static IReadOnlyList<MediaViewModel> GetSortedSongs(IEnumerable<MediaViewModel> songs)
    {
        return songs
            .OrderBy(m => m.MediaInfo.MusicProperties.TrackNumber)
            .ThenBy(m => m.Name, StringComparer.CurrentCulture)
            .ToList();
    }
}
