using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Rise.Library;

namespace Rise.App.Player;

// Album page reached by clicking an album in the artist or albums hub. Shows the cover and that album's tracks.
public sealed partial class AlbumDetailsPage : UserControl
{
    // The cover moves at a fraction of the scroll speed to give a parallax effect.
    private const double ParallaxFactor = 0.4;

    private readonly PlayerViewModel viewModel;
    private readonly LibraryHubEntry album;
    private readonly LibraryHubEntry[] tracks;

    public AlbumDetailsPage(PlayerViewModel viewModel, LibraryHubEntry album, System.Collections.Generic.IEnumerable<IndexedMediaItem> libraryItems)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.album = album;

        var albumPaths = new System.Collections.Generic.HashSet<string>(album.Paths, StringComparer.OrdinalIgnoreCase);
        tracks = LibraryHubEntries.Build(LibraryHubKind.Songs, libraryItems
                .Where(i => !LibraryHubEntries.IsVideo(i) && albumPaths.Contains(i.Path)))
            .OrderBy(t => t.TrackNumber)
            .ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        AlbumName.Text = album.Title;
        ArtistText.Text = album.Artist;
        StatsText.Text = LibraryHubEntries.StatsText(tracks.Length, 1, TimeSpan.FromTicks(tracks.Sum(t => t.Duration.Ticks)));
        SongsList.ItemsSource = tracks;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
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

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        ApplyDefaultTextColor();
        var videoTask = ArtistCardArtwork.LoadAlbumHeroVideoAsync(album.Title, album.Artist);
        var cover = await AlbumCardArtwork.LoadAsync(album);
        if (cover is not null)
        {
            HeroImage.Source = new BitmapImage(cover);
            SetPageBackground(await ArtistArtColor.DominantAsync(cover));
        }

        if (await videoTask is { } video) StartHeroVideo(video);
    }

    // Streams Apple's animated album art. Muted and looping, with the cover kept underneath until the first frame is ready.
    private void StartHeroVideo(Uri video)
    {
        var player = new Windows.Media.Playback.MediaPlayer
        {
            IsLoopingEnabled = true,
            IsMuted = true,
            AutoPlay = false,
        };
        player.MediaOpened += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            HeroImage.Visibility = Visibility.Collapsed;
            HeroVideo.Visibility = Visibility.Visible;
        });
        player.MediaFailed += (_, _) => DispatcherQueue.TryEnqueue(() => HeroVideo.Visibility = Visibility.Collapsed);

        HeroVideo.SetMediaPlayer(player);
        player.Source = Windows.Media.Core.MediaSource.CreateFromUri(video);
        player.Play();
    }

    // Without a colour from the cover, text follows the app theme so it stays readable in light and dark mode.
    private void ApplyDefaultTextColor()
    {
        if (Application.Current.Resources.TryGetValue("TextFillColorPrimaryBrush", out var resource) && resource is SolidColorBrush brush)
            TextBrush.Color = brush.Color;
        else
            TextBrush.Color = ActualTheme == ElementTheme.Light ? Windows.UI.Color.FromArgb(255, 0x1A, 0x1A, 0x1A) : Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF);
    }

    // The hero fades from transparent at the top into the cover colour, which is also the page backdrop.
    private void SetPageBackground(Windows.UI.Color color)
    {
        PageTint.Color = color;
        HeroFadeBottom.Color = color;
    }

    // The whole hero moves together, so the gradient stays aligned with the cover.
    private void OnPageScrollChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        HeroImageOffset.Y = PageScroll.VerticalOffset * ParallaxFactor;

        // Pauses the album video while the hero is off screen, so decoding does not compete with scrolling.
        var player = HeroVideo.MediaPlayer;
        if (player is null) return;
        var heroVisible = PageScroll.VerticalOffset < Hero.ActualHeight;
        if (heroVisible && player.PlaybackSession.PlaybackState != Windows.Media.Playback.MediaPlaybackState.Playing) player.Play();
        else if (!heroVisible && player.PlaybackSession.PlaybackState == Windows.Media.Playback.MediaPlaybackState.Playing) player.Pause();
    }

    private void OnHeroSizeChanged(object sender, SizeChangedEventArgs e)
    {
        HeroMedia.Height = e.NewSize.Height * (1 + ParallaxFactor);
        HeroMedia.Width = e.NewSize.Width;
    }

    private void OnPlayClick(object sender, RoutedEventArgs e) => _ = viewModel.OpenAsync(album.Paths, scanFolder: false);

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = viewModel.OpenShuffledAsync(album.Paths);

    private void OnSongClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LibraryHubEntry song) return;
        var paths = tracks.Select(t => t.Paths[0]).ToArray();
        var index = Array.IndexOf(paths, song.Paths[0]);
        _ = viewModel.SetQueuePathsAsync(paths, Math.Max(index, 0));
    }
}
