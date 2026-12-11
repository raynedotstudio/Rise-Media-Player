using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Rise.Library;

namespace Rise.App.Player;

// Album page reached by clicking an album in the artist or albums hub. Shows the cover and that album's tracks.
public sealed partial class AlbumDetailsPage : UserControl
{
    private readonly PlayerViewModel viewModel;
    private readonly LibraryHubEntry album;
    private readonly LibraryHubEntry[] tracks;

    public AlbumDetailsPage(PlayerViewModel viewModel, LibraryHubEntry album, IEnumerable<IndexedMediaItem> libraryItems)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.album = album;

        var albumPaths = new HashSet<string>(album.Paths, StringComparer.OrdinalIgnoreCase);
        tracks = LibraryHubEntries.Build(LibraryHubKind.Songs, libraryItems
                .Where(i => !LibraryHubEntries.IsVideo(i) && albumPaths.Contains(i.Path)))
            .OrderBy(t => t.TrackNumber)
            .ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        TitleText.Text = album.Title;
        SubtitleText.Text = album.Artist;
        CaptionText.Text = GetSubtext(album.Year, tracks.Length, TimeSpan.FromTicks(tracks.Sum(t => t.Duration.Ticks)));
        ItemList.ItemsSource = tracks;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        PlayButton.Click += OnPlayClick;
        ShuffleButton.Click += OnShuffleClick;
        AddToQueueItem.Click += OnAddToQueueClick;
        ArtistButton.Click += OnArtistClick;
        ItemList.ItemClick += OnSongClick;
        ItemList.RightTapped += OnSongRightTapped;
    }

    public event EventHandler<string>? ArtistOpened;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        var cover = await AlbumCardArtwork.LoadAsync(album);
        if (cover is not null)
        {
            CoverArtBrush.ImageSource = new BitmapImage(cover);
            CoverArtPlaceholder.Visibility = Visibility.Collapsed;
        }

        var video = await ArtistCardArtwork.LoadAlbumHeroVideoAsync(album.Title, album.Artist);
        if (video is not null) StartHeroVideo(video);
    }

    // Streams the album's Apple Music animated art. The static cover stays underneath until the first frame is ready.
    private void StartHeroVideo(Uri video)
    {
        var player = new Windows.Media.Playback.MediaPlayer
        {
            IsLoopingEnabled = true,
            IsMuted = true,
            AutoPlay = false,
        };
        player.MediaOpened += (_, _) => DispatcherQueue.TryEnqueue(() => HeroVideo.Visibility = Visibility.Visible);
        player.MediaFailed += (_, _) => DispatcherQueue.TryEnqueue(() => HeroVideo.Visibility = Visibility.Collapsed);

        HeroVideo.SetMediaPlayer(player);
        player.Source = Windows.Media.Core.MediaSource.CreateFromUri(video);
        player.Play();
    }

    // Stops streaming when the page is left so the video does not keep decoding in the background.
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        var player = HeroVideo.MediaPlayer;
        if (player is null) return;
        player.Pause();
        HeroVideo.SetMediaPlayer(null);
        player.Dispose();
    }

    private void OnArtistClick(object sender, RoutedEventArgs e) => ArtistOpened?.Invoke(this, album.Artist);

    private void OnPlayClick(object sender, RoutedEventArgs e) => _ = viewModel.OpenAsync(album.Paths, scanFolder: false);

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = viewModel.OpenShuffledAsync(album.Paths);

    private void OnAddToQueueClick(object sender, RoutedEventArgs e) => viewModel.EnqueuePaths(album.Paths, playNext: false);

    private void OnSongClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LibraryHubEntry song) return;
        var paths = tracks.Select(t => t.Paths[0]).ToArray();
        var index = Array.IndexOf(paths, song.Paths[0]);
        _ = viewModel.SetQueuePathsAsync(paths, Math.Max(index, 0));
    }

    // Track rows get the song menu. Show artist opens this album's artist, and Show album is left out since this page is that album.
    private void OnSongRightTapped(object sender, RightTappedRoutedEventArgs e) =>
        LibraryContextMenu.Show(e.OriginalSource, ItemList, e.GetPosition(ItemList), LibraryHubKind.Songs, viewModel,
            showAlbum: null,
            showArtist: _ => ArtistOpened?.Invoke(this, album.Artist));

    private static string GetSubtext(uint year, int songsCount, TimeSpan duration)
    {
        var songs = songsCount == 1 ? "1 song" : $"{songsCount} songs";
        var runtime = LibraryHubEntries.RuntimeLabel(duration);
        var prefix = year == 0 ? string.Empty : $"{year} \u2022 ";
        return $"{prefix}{songs} \u2022 {runtime}";
    }
}
