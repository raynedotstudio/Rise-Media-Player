using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Screenbox.Core.Factories;

namespace Screenbox.Core.ViewModels;

public sealed partial class ArtistViewModel : ObservableRecipient
{
    public ObservableCollection<MediaViewModel> RelatedSongs { get; }

    public string Name { get; }

    public string ArtistKey => ArtistViewModelFactory.GetArtistKey(Name);

    public IReadOnlyList<MediaViewModel> OrderedSongs => GetAlbumSortedSongs(RelatedSongs);

    public bool HasSongs => RelatedSongs.Count > 0;

    public ArtistViewModel() : this(string.Empty) { }

    public ArtistViewModel(string artist)
    {
        Name = artist;
        RelatedSongs = new ObservableCollection<MediaViewModel>();
        RelatedSongs.CollectionChanged += RelatedSongsOnCollectionChanged;
    }

    private void RelatedSongsOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasSongs));
    }

    private static List<MediaViewModel> GetAlbumSortedSongs(IEnumerable<MediaViewModel> songs)
    {
        return songs
            .OrderByDescending(m => m.Album?.Year ?? 0)
            .ThenBy(m => m.MediaInfo.MusicProperties.TrackNumber)
            .ThenBy(m => m.Name, StringComparer.CurrentCulture)
            .ToList();
    }
}
