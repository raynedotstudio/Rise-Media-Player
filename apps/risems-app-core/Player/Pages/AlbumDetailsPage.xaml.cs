using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Rise.Library;

namespace Rise.App.Player;

// Album page reached by clicking an album in the artist or albums hub. Mirrors the artist page: a parallax hero, then the tracks and this album's music videos.
public sealed partial class AlbumDetailsPage : UserControl
{
    private const double ParallaxFactor = 0.4;

    private readonly PlayerViewModel viewModel;
    private readonly LibraryHubEntry album;
    private readonly LibraryHubEntry[] tracks;
    private Windows.UI.Color? sourceColor;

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
        StatsText.Text = GetSubtext(album.Year, tracks.Length, TimeSpan.FromTicks(tracks.Sum(t => t.Duration.Ticks)));
        ItemList.ItemsSource = tracks;

        ApplyDefaultTextColor();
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
    public event EventHandler<Windows.UI.Color>? TintRequested;
    public event EventHandler<ElementTheme>? AppThemeRequested;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        ActualThemeChanged += OnPageThemeChanged;
        PlayerSettings.AdaptiveAppThemeChanged += OnAdaptiveSettingChanged;
        Unloaded += (_, _) => PlayerSettings.AdaptiveAppThemeChanged -= OnAdaptiveSettingChanged;

        var mediaTask = ArtistCardArtwork.LoadAlbumHeroMediaAsync(album.Title, album.Artist);
        var coverTask = AlbumCardArtwork.LoadAsync(album);
        await Task.WhenAll(mediaTask, coverTask);

        var media = mediaTask.Result;
        var cover = coverTask.Result;
        var source = media?.BackgroundColor;
        if (source is null && cover is not null) source = await ArtistArtColor.DominantAsync(cover);

        // The colour is applied before the hero appears, so the image never shows on a bare background.
        if (source is { } color) SetPageBackground(color);
        if (cover is not null)
        {
            HeroImage.Source = new BitmapImage(cover);
            FadeInHero();
        }
        if (media?.Video is { } video) StartHeroVideo(video);

        _ = LoadMusicVideosAsync();
    }

    // Without an Apple colour, text follows the app theme so it stays readable in light and dark mode.
    private void ApplyDefaultTextColor()
    {
        if (sourceColor is not null) return;
        if (Application.Current.Resources.TryGetValue("TextFillColorPrimaryBrush", out var resource) && resource is SolidColorBrush brush)
            TextBrush.Color = brush.Color;
        else
            TextBrush.Color = ActualTheme == ElementTheme.Light ? Windows.UI.Color.FromArgb(255, 0x1A, 0x1A, 0x1A) : Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF);
    }

    // The source colour is Apple's background, or the cover's dominant colour when Apple has none.
    private void SetPageBackground(Windows.UI.Color source)
    {
        sourceColor = source;
        ApplyPageColours();
    }

    // Light theme gets a light tint with black text; dark theme gets a deep shade with white text.
    private void ApplyPageColours()
    {
        if (sourceColor is not { } source) return;
        var (background, text) = ArtistArtColor.ForTheme(source, ActualTheme == ElementTheme.Light);
        FadeInBackground(background);
        HeroFadeBottom.Color = background;
        TextBrush.Color = text;
        // Adaptive theme uses Apple's own colour for the window, so the generated variant never reaches the chrome.
        TintRequested?.Invoke(this, PlayerSettings.LoadAdaptiveAppTheme() ? source : background);
        AppThemeRequested?.Invoke(this, ArtistArtColor.IsLight(source) ? ElementTheme.Light : ElementTheme.Dark);
    }

    private void OnAdaptiveSettingChanged(bool enabled) => ApplyPageColours();

    private void OnPageThemeChanged(FrameworkElement sender, object args)
    {
        if (sourceColor is null) ApplyDefaultTextColor();
        else ApplyPageColours();
    }

    // Fades the page colour in from transparent, and fades the hero into it so the title stays readable over the artwork.
    private void FadeInBackground(Windows.UI.Color color)
    {
        var animation = new Microsoft.UI.Xaml.Media.Animation.ColorAnimation
        {
            From = PageTint.Color,
            To = color,
            Duration = new Duration(TimeSpan.FromMilliseconds(400)),
            EnableDependentAnimation = true,
        };
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(animation, PageTint);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(animation, "Color");
        var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Begin();
    }

    // Fades the hero media in once its first frame or cover is ready.
    private void FadeInHero()
    {
        var animation = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(400)),
        };
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(animation, HeroMedia);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(animation, "Opacity");
        var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Begin();
    }

    // Streams the album's Apple Music animated art. The cover stays underneath until the first frame is ready.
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
            FadeInHero();
        });
        player.MediaFailed += (_, _) => DispatcherQueue.TryEnqueue(() => HeroVideo.Visibility = Visibility.Collapsed);

        HeroVideo.SetMediaPlayer(player);
        player.Source = Windows.Media.Core.MediaSource.CreateFromUri(video);
        player.Play();
    }

    // Only videos whose titles match a track on this album, in the album's track order. The section stays hidden without yt-dlp or when none match.
    private async Task LoadMusicVideosAsync()
    {
        MusicVideosSection.Visibility = Visibility.Collapsed;
        MusicVideosProgress.IsActive = false;
        MusicVideosProgress.Visibility = Visibility.Collapsed;
        if (!YtDlp.IsInstalled()) return;

        // The header and ring show during the search. The section stays hidden when nothing is found.
        MusicVideosSection.Visibility = Visibility.Visible;
        MusicVideosProgress.Visibility = Visibility.Visible;
        MusicVideosProgress.IsActive = true;
        MusicVideosList.ItemsSource = null;

        var trackTitles = tracks.Select(t => t.Title).ToList();
        var videos = (await ArtistCardArtwork.FindAlbumMusicVideosAsync(album.Artist, trackTitles, album.Year))
            .OrderBy(v => TrackIndex(v.Title))
            .ToList();
        if (videos.Count == 0)
        {
            var channelSet = new HashSet<string>(trackTitles, StringComparer.OrdinalIgnoreCase);
            videos = (await ArtistCardArtwork.LoadMusicVideosAsync(album.Artist))
                .Where(v => channelSet.Any(t => t.Length >= 4 && v.Title.Contains(t, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(v => TrackIndex(v.Title))
                .ToList();
        }
        MusicVideosProgress.IsActive = false;
        MusicVideosProgress.Visibility = Visibility.Collapsed;
        if (videos.Count == 0)
        {
            MusicVideosSection.Visibility = Visibility.Collapsed;
            return;
        }

        var entries = videos.Select(v => new LibraryHubEntry
        {
            Title = ArtistCardArtwork.CleanMusicVideoTitle(v.Title, album.Artist),
            Album = v.Album,
            Artist = album.Artist,
            TrackNumber = v.TrackNumber,
            Duration = v.Duration,
            Paths = new[] { v.Stream },
        }).ToList();

        foreach (var entry in entries)
        {
            entry.Card.ArtVisibility = Visibility.Visible;
            entry.Card.PlaceholderVisibility = Visibility.Collapsed;
            entry.PlayCommand = new RelayCommand(() => _ = PlayMusicVideoAsync(entry));
        }

        // Thumbnails are the YouTube video frames.
        for (var i = 0; i < entries.Count; i++)
        {
            if (!Uri.TryCreate(videos[i].ArtworkUrl, UriKind.Absolute, out var uri)) continue;
            entries[i].Card.Cover = new BitmapImage(uri);
            entries[i].Card.PlaceholderVisibility = Visibility.Collapsed;
        }

        MusicVideosList.ItemsSource = entries;
        MusicVideosSection.Visibility = Visibility.Visible;
    }

    // Position of a track on this album, or a large value when the video's track is not on it.
    private int TrackIndex(string title)
    {
        var index = Array.FindIndex(tracks, t => string.Equals(t.Title, title, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : int.MaxValue;
    }

    private void OnMusicVideoClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) _ = PlayMusicVideoAsync(entry);
    }

    // Music videos are stored as YouTube watch URLs, so they play through the normal stream path.
    private async Task PlayMusicVideoAsync(LibraryHubEntry entry)
    {
        var watchUrl = MediaSource.YtdlSearchQuery(entry.Paths[0]);
        if (watchUrl is null)
        {
            viewModel.Error = "Could not find this music video on YouTube. Check that yt-dlp is installed.";
            return;
        }
        await viewModel.OpenAsync(new[] { watchUrl }, scanFolder: false);
    }

    private void OnCardContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Phase != 0 || args.ItemContainer is not { Tag: null } container) return;
        container.Tag = true;
        LibraryHubController.AttachCardHover(container);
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

    // Pauses the header video while the hero is off screen, so decoding does not compete with scrolling.
    private void OnPageScrollChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        HeroImageOffset.Y = PageScroll.VerticalOffset * ParallaxFactor;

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
