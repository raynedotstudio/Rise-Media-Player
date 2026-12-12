using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Rise.Library;

namespace Rise.App.Player;

// Artist page reached by clicking an artist in the hub. Shows a hero with Play/Shuffle and that artist's albums.
public sealed partial class HubArtistDetailsPage : UserControl
{
    // The hero image moves at a fraction of the scroll speed to give a parallax effect.
    private const double ParallaxFactor = 0.4;

    private readonly PlayerViewModel viewModel;
    private readonly string artistName;
    private readonly IReadOnlyList<string> artistPaths;
    private readonly IReadOnlyList<LibraryHubEntry> albums;
    private readonly IReadOnlyList<LibraryHubEntry> songs;
    private readonly List<LibraryHubEntry> displayedSongs;
    private readonly List<IndexedMediaItem> libraryMusic;
    private Windows.UI.Color? sourceColor;

    // Raised when a related artist is clicked, so the hub can open that artist's page.
    public event EventHandler<string>? ArtistOpened;

    // Raised when an album is clicked, so the hub can open that album's page.
    public event EventHandler<LibraryHubEntry>? AlbumOpened;
    public event EventHandler<string>? AlbumNameOpened;

    // Raised with the artist colour pulled from Apple Music, so the hub can tint the window behind the navigation.
    public event EventHandler<Windows.UI.Color>? TintRequested;
    public event EventHandler<ElementTheme>? AppThemeRequested;

    private bool scrollToInfoOnLoad;
    private List<LibraryHubEntry> relatedArtists = new();

    public HubArtistDetailsPage(PlayerViewModel viewModel, string artistName, IEnumerable<IndexedMediaItem> libraryItems)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.artistName = artistName;
        libraryMusic = libraryItems.Where(i => !LibraryHubEntries.IsVideo(i)).ToList();

        var tracks = libraryMusic
            .Where(i => string.Equals(i.Artist, artistName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        artistPaths = tracks.Select(t => t.Path).ToList();

        // Albums come from the same aggregation as the Albums hub, limited to this artist's files.
        albums = LibraryHubEntries.Build(LibraryHubKind.Albums, tracks)
            .OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        songs = LibraryHubEntries.Build(LibraryHubKind.Songs, tracks)
            .OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        ArtistName.Text = artistName;
        AlbumsList.ItemsSource = albums;
        // Songs are grouped by album, in track-number order within each album.
        var albumGroups = songs
            .GroupBy(s => string.IsNullOrWhiteSpace(s.Album) ? "Unknown album" : s.Album, StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new LibraryHubGroup(g.Key, g.OrderBy(s => s.TrackNumber).ThenBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase)))
            .ToList();
        displayedSongs = albumGroups.SelectMany(g => g).ToList();
        SongsList.ItemsSource = new CollectionViewSource { IsSourceGrouped = true, Source = albumGroups }.View;
        SongsZoomedOutList.ItemsSource = albumGroups;
        SongsZoom.ViewChangeCompleted -= OnSongsViewChangeCompleted;
        SongsZoom.ViewChangeCompleted += OnSongsViewChangeCompleted;
        StatsText.Text = LibraryHubEntries.StatsText(songs.Count, albums.Count, MainGenre(), TimeSpan.FromTicks(songs.Sum(s => s.Duration.Ticks)));
        // Artists without songs in the library get no discography section, stats or command bar.
        var hasSongs = songs.Count > 0;
        DiscographySection.Visibility = hasSongs ? Visibility.Visible : Visibility.Collapsed;
        StatsText.Visibility = hasSongs ? Visibility.Visible : Visibility.Collapsed;
        CommandBar.Visibility = hasSongs ? Visibility.Visible : Visibility.Collapsed;
        ContentSwitch.SelectionChanged += OnContentSwitchChanged;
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
        ActualThemeChanged += OnPageThemeChanged;
        PlayerSettings.AdaptiveAppThemeChanged += OnAdaptiveSettingChanged;
        Unloaded += (_, _) => PlayerSettings.AdaptiveAppThemeChanged -= OnAdaptiveSettingChanged;
        ApplyDefaultTextColor();
        await LoadHeroAsync();
        await LoadAlbumCoversAsync();
        _ = LoadRelatedArtistsAsync();
        _ = LoadArtistInfoAsync();
        if (scrollToInfoOnLoad) ScrollToArtistInfo();
        _ = LoadMusicVideosAsync();
    }

    // Loads the Apple biography into the Info flyout. Skipped, and the button hidden, when artist info is off.
    private async Task LoadArtistInfoAsync()
    {
        if (!PlayerSettings.LoadArtistInfo())
        {
            HeroInfoButton.Visibility = Visibility.Collapsed;
            return;
        }

        HeroInfoButton.Visibility = Visibility.Visible;
        var bio = await ArtistCardArtwork.LoadBioAsync(artistName);
        ArtistInfoText.Blocks.Clear();
        ArtistInfoText.Blocks.Add(BioParser.ToParagraph(bio ?? "No biography is available for this artist on Apple Music."));
    }

    // Called before the page is shown, so the info flyout opens once the layout exists.
    public void ScrollToArtistInfoOnLoad() => scrollToInfoOnLoad = true;

    // Opens the artist info flyout from the Info button. Used by the Info button and the right-click menu.
    public void ScrollToArtistInfo()
    {
        if (!HeroInfoButton.IsLoaded || FlyoutBase.GetAttachedFlyout(HeroInfoButton) is null) return;
        FlyoutBase.ShowAttachedFlyout(HeroInfoButton);
    }

    // The genre this artist's files are most often tagged with, or null when none are tagged.
    private string? MainGenre() => libraryMusic
        .Where(i => string.Equals(i.Artist, artistName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(i.Genre))
        .GroupBy(i => i.Genre!, StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(g => g.Count())
        .Select(g => g.Key)
        .FirstOrDefault();

    // Same main genre from the library first, then Apple's similar artists. Duplicates and this artist are dropped.
    private async Task LoadRelatedArtistsAsync()
    {
        var names = new List<string>();
        var mainGenre = MainGenre();
        if (mainGenre is not null)
        {
            names.AddRange(libraryMusic
                .Where(i => string.Equals(i.Genre, mainGenre, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(i.Artist))
                .Select(i => i.Artist!)
                .Distinct(StringComparer.OrdinalIgnoreCase));
        }

        // With similar artists off, only artists already in the library are shown and the switch is hidden.
        var similarEnabled = PlayerSettings.LoadSimilarArtists();
        RelatedSwitch.Visibility = similarEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (similarEnabled) names.AddRange(await ArtistCardArtwork.LoadSimilarArtistsAsync(artistName));

        var related = names
            .Where(n => !string.Equals(n, artistName, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(24)
            .Select(n => new LibraryHubEntry { Title = n, Artist = n })
            .ToList();
        if (related.Count == 0) return;

        relatedArtists = related;
        ApplyRelatedFilter();
        foreach (var item in related) _ = LoadRelatedArtistArtAsync(item);
    }

    // Shows related artists that are, or are not, in the library, based on the segmented control.
    private void ApplyRelatedFilter()
    {
        var libraryArtists = new HashSet<string>(
            libraryMusic.Where(i => !string.IsNullOrWhiteSpace(i.Artist)).Select(i => i.Artist!),
            StringComparer.OrdinalIgnoreCase);
        var wantInLibrary = !PlayerSettings.LoadSimilarArtists() || RelatedSwitch.SelectedIndex == 0;
        var shown = relatedArtists
            .Where(a => libraryArtists.Contains(a.Title) == wantInLibrary)
            .ToList();
        RelatedArtistsList.ItemsSource = shown;
        RelatedArtistsList.Visibility = shown.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // Music videos come from the artist's YouTube channel. The section stays hidden without yt-dlp, when the option is off, or when none exist.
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

        var videos = await ArtistCardArtwork.LoadMusicVideosAsync(artistName);
        MusicVideosProgress.IsActive = false;
        MusicVideosProgress.Visibility = Visibility.Collapsed;
        if (videos.Count == 0)
        {
            MusicVideosSection.Visibility = Visibility.Collapsed;
            return;
        }

        var entries = videos.Select(v => new LibraryHubEntry
        {
            Title = ArtistCardArtwork.CleanMusicVideoTitle(v.Title, artistName),
            Album = v.Album,
            Artist = artistName,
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

    // The segmented control raises SelectionChanged while InitializeComponent runs, before the library data is set, so ignore it until the page is ready.
    private void OnRelatedSwitchChanged(object sender, SelectionChangedEventArgs e)
    {
        if (libraryMusic is not null) ApplyRelatedFilter();
    }

    private void OnCardContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Phase != 0 || args.ItemContainer is not { Tag: null } container) return;
        container.Tag = true;
        LibraryHubController.AttachCardHover(container);
    }

    // Related artists use the same artist card as the Artists hub, so their photo fills Card.Cover.
    private static async Task LoadRelatedArtistArtAsync(LibraryHubEntry artist)
    {
        var uri = await ArtistCardArtwork.LoadAsync(artist.Title, ArtistArtKind.Photo);
        if (uri is null) return;

        artist.Card.Cover = new BitmapImage(uri);
        artist.Card.PlaceholderVisibility = Visibility.Collapsed;
    }

    private void OnRelatedArtistClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry artist) ArtistOpened?.Invoke(this, artist.Title);
    }

    // Fades the page colour in from transparent rather than snapping to it.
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

    // Fades the hero media in once its first frame or photo is ready.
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

    private async Task LoadHeroAsync()
    {
        // The photo and the Apple page are fetched together, so the photo shows without waiting for the video lookup.
        var photoTask = ArtistCardArtwork.LoadAsync(artistName, ArtistArtKind.Photo);
        var media = await ArtistCardArtwork.LoadHeroMediaAsync(artistName);
        if (media?.BackgroundColor is { } background) SetPageBackground(background);
        _ = LoadHeroLogoAsync();

        var photo = await photoTask;
        if (photo is not null)
        {
            HeroImage.Source = new BitmapImage(photo);
            HeroImage.Visibility = Visibility.Visible;
            FadeInHero();
            if (media?.BackgroundColor is null)
            {
                var dominant = await ArtistArtColor.DominantAsync(photo);
                SetPageBackground(dominant);
            }
        }

        if (media?.Video is { } video) StartHeroVideo(video);
    }

    // Streams the header video straight from Apple Music (never cached). Muted and looping, with the photo
    // kept underneath until the first frame is ready so there is no blank hero while it buffers.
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

    // Without an Apple text colour, text follows the app theme so it stays readable in light and dark mode.
    private void ApplyDefaultTextColor()
    {
        if (sourceColor is not null) return;
        if (Application.Current.Resources.TryGetValue("TextFillColorPrimaryBrush", out var resource) && resource is SolidColorBrush brush)
            TextBrush.Color = brush.Color;
        else
            TextBrush.Color = ActualTheme == ElementTheme.Light ? Windows.UI.Color.FromArgb(255, 0x1A, 0x1A, 0x1A) : Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF);
    }

    // The source colour is Apple's background, or the photo's dominant colour when Apple has none.
    private void SetPageBackground(Windows.UI.Color source)
    {
        sourceColor = source;
        ApplyPageColours();
    }

    // The page shows a light tint with black text in light theme, and a deep shade with white text in dark theme.
    // The hero fades into that background, and the window tint follows it.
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
        _ = LoadHeroLogoAsync();
    }

    // The logo stands in for the name text, so the name is only hidden once a logo has loaded.
    private async Task LoadHeroLogoAsync()
    {
        var logo = await ArtistCardArtwork.LoadAsync(artistName, ArtistArtKind.Logo);
        if (logo is null) return;

        var tinted = await ArtistLogoTint.ForThemeAsync(logo, ActualTheme == ElementTheme.Light);
        ArtistLogo.Source = new BitmapImage(tinted);
        ArtistLogo.Visibility = Visibility.Visible;
        ArtistName.Visibility = Visibility.Collapsed;
    }

    private async Task LoadAlbumCoversAsync()
    {
        var loads = albums.Select(async album =>
        {
            album.PlayCommand ??= new RelayCommand(() => _ = viewModel.OpenAsync(album.Paths, scanFolder: false));
            album.OpenCommand ??= new RelayCommand(() => AlbumOpened?.Invoke(this, album));

            var uri = await AlbumCardArtwork.LoadAsync(album);
            if (uri is null) return;

            album.Card.Cover = new BitmapImage(uri);
            album.Card.PlaceholderVisibility = Visibility.Collapsed;
        });
        await Task.WhenAll(loads);
    }

    // The whole hero (photo, video and fade) moves together, so the gradient stays aligned with the artwork.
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

    private void OnInfoClick(object sender, RoutedEventArgs e) => ScrollToArtistInfo();

    private void OnSongRightTapped(object sender, RightTappedRoutedEventArgs e) =>
        LibraryContextMenu.Show(e.OriginalSource, SongsList, e.GetPosition(SongsList), LibraryHubKind.Songs, viewModel,
            showAlbum: name => AlbumNameOpened?.Invoke(this, name),
            showArtist: null);

    private void OnAlbumRightTapped(object sender, RightTappedRoutedEventArgs e) =>
        ShowMenu(e, LibraryHubKind.Albums, AlbumsList);

    private void ShowMenu(RightTappedRoutedEventArgs e, LibraryHubKind kind, UIElement anchor) =>
        LibraryContextMenu.Show(e.OriginalSource, anchor, e.GetPosition(anchor), kind, viewModel,
            showAlbum: null,
            showArtist: null);

    private void OnPlayClick(object sender, RoutedEventArgs e) => _ = viewModel.OpenAsync(artistPaths.ToArray(), scanFolder: false);

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = viewModel.OpenShuffledAsync(artistPaths.ToArray());

    private void OnAddToQueueClick(object sender, RoutedEventArgs e) => viewModel.EnqueuePaths(artistPaths.ToArray(), playNext: false);

    private void OnAlbumClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry album) AlbumOpened?.Invoke(this, album);
    }

    private void OnSongClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LibraryHubEntry song) return;
        // Queue in the same album and track order the list displays.
        var paths = displayedSongs.Select(s => s.Paths[0]).ToArray();
        var index = Array.IndexOf(paths, song.Paths[0]);
        _ = viewModel.SetQueuePathsAsync(paths, Math.Max(index, 0));
    }

    private void OnContentSwitchChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AlbumsList is null || SongsZoom is null) return;
        var showSongs = ContentSwitch.SelectedIndex == 1;
        AlbumsList.Visibility = showSongs ? Visibility.Collapsed : Visibility.Visible;
        SongsZoom.Visibility = showSongs ? Visibility.Visible : Visibility.Collapsed;
    }

    // Clicking an album header in the zoomed-out view scrolls the songs list to that album's first track.
    private void OnSongsViewChangeCompleted(object? sender, SemanticZoomViewChangedEventArgs e)
    {
        if (e.IsSourceZoomedInView || e.DestinationItem.Item is not LibraryHubGroup group || group.Count == 0) return;
        SongsList.ScrollIntoView(group[0]);
    }
}
