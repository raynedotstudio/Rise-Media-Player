using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
    private readonly List<IndexedMediaItem> libraryMusic;
    private Windows.UI.Color? logoTextColor;

    // Raised when a related artist is clicked, so the hub can open that artist's page.
    public event EventHandler<string>? ArtistOpened;

    // Raised when an album is clicked, so the hub can open that album's page.
    public event EventHandler<LibraryHubEntry>? AlbumOpened;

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
        SongsList.ItemsSource = songs;
        StatsText.Text = LibraryHubEntries.StatsText(songs.Count, albums.Count, TimeSpan.FromTicks(songs.Sum(s => s.Duration.Ticks)));
        // Artists without songs in the library get no discography section at all.
        DiscographySection.Visibility = songs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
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
        ApplyDefaultTextColor();
        await LoadHeroAsync();
        await LoadAlbumCoversAsync();
        _ = LoadRelatedArtistsAsync();
    }

    // Same main genre from the library first, then Apple's similar artists. Duplicates and this artist are dropped.
    private async Task LoadRelatedArtistsAsync()
    {
        var names = new List<string>();
        var mainGenre = libraryMusic
            .Where(i => string.Equals(i.Artist, artistName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(i.Genre))
            .GroupBy(i => i.Genre!, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();
        if (mainGenre is not null)
        {
            names.AddRange(libraryMusic
                .Where(i => string.Equals(i.Genre, mainGenre, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(i.Artist))
                .Select(i => i.Artist!)
                .Distinct(StringComparer.OrdinalIgnoreCase));
        }

        names.AddRange(await ArtistCardArtwork.LoadSimilarArtistsAsync(artistName));

        var related = names
            .Where(n => !string.Equals(n, artistName, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(24)
            .Select(n => new RelatedArtistItem(n))
            .ToList();
        if (related.Count == 0) return;

        RelatedArtistsList.ItemsSource = related;
        RelatedArtistsList.Visibility = Visibility.Visible;
        foreach (var item in related) _ = item.LoadImageAsync();
    }

    private void OnRelatedArtistClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is RelatedArtistItem artist) ArtistOpened?.Invoke(this, artist.Name);
    }

    private async Task LoadHeroAsync()
    {
        // The photo and the Apple page are fetched together, so the photo shows without waiting for the video lookup.
        var photoTask = ArtistCardArtwork.LoadAsync(artistName, ArtistArtKind.Photo);
        var media = await ArtistCardArtwork.LoadHeroMediaAsync(artistName);
        if (media?.BackgroundColor is { } background) SetPageBackground(background, media.TextColor);
        _ = LoadHeroLogoAsync();

        var photo = await photoTask;
        if (photo is not null)
        {
            HeroImage.Source = new BitmapImage(photo);
            HeroImage.Visibility = Visibility.Visible;
            if (media?.BackgroundColor is null) SetPageBackground(await ArtistArtColor.DominantAsync(photo), media?.TextColor);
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
        });
        player.MediaFailed += (_, _) => DispatcherQueue.TryEnqueue(() => HeroVideo.Visibility = Visibility.Collapsed);

        HeroVideo.SetMediaPlayer(player);
        player.Source = Windows.Media.Core.MediaSource.CreateFromUri(video);
        player.Play();
    }

    // Without an Apple text colour, text follows the app theme so it stays readable in light and dark mode.
    private void ApplyDefaultTextColor()
    {
        if (logoTextColor is not null) return;
        if (Application.Current.Resources.TryGetValue("TextFillColorPrimaryBrush", out var resource) && resource is SolidColorBrush brush)
            TextBrush.Color = brush.Color;
        else
            TextBrush.Color = ActualTheme == ElementTheme.Light ? Windows.UI.Color.FromArgb(255, 0x1A, 0x1A, 0x1A) : Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF);
    }

    // The hero fades from transparent at the top into the artist colour, which is also the page backdrop.
    // Apple's text colour, when supplied, styles the hero name, the Albums heading and the logo.
    private void SetPageBackground(Windows.UI.Color color, Windows.UI.Color? textColor)
    {
        PageTint.Color = color;
        HeroFadeBottom.Color = color;
        if (textColor is { } text)
        {
            // Apple's text colour is applied to every text element through the shared brush.
            TextBrush.Color = text;
            ArtistName.Foreground = new SolidColorBrush(text);
            logoTextColor = text;
        }
    }

    // The logo stands in for the name text, so the name is only hidden once a logo has loaded.
    private async Task LoadHeroLogoAsync()
    {
        var logo = await ArtistCardArtwork.LoadAsync(artistName, ArtistArtKind.Logo);
        if (logo is null) return;

        var tinted = await ArtistLogoTint.ForThemeAsync(logo, ActualTheme == ElementTheme.Light, logoTextColor);
        ArtistLogo.Source = new BitmapImage(tinted);
        ArtistLogo.Visibility = Visibility.Visible;
        ArtistName.Visibility = Visibility.Collapsed;
    }

    private async Task LoadAlbumCoversAsync()
    {
        foreach (var album in albums)
        {
            var uri = await AlbumCardArtwork.LoadAsync(album);
            if (uri is null) continue;

            album.Card.Cover = new BitmapImage(uri);
            album.Card.PlaceholderVisibility = Visibility.Collapsed;
        }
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

    private async void OnInfoClick(object sender, RoutedEventArgs e)
    {
        var bioTask = ArtistCardArtwork.LoadBioAsync(artistName);
        var bio = await bioTask;

        var text = new RichTextBlock { TextWrapping = TextWrapping.Wrap };
        text.Blocks.Add(BioParser.ToParagraph(bio ?? "No biography is available for this artist on Apple Music."));

        var body = new ScrollViewer { MaxHeight = 420, Content = text };
        var content = new Grid();

        content.Children.Add(new StackPanel
        {

            Children = { body },
        });

        var dialog = new ContentDialog
        {
            Title = artistName,
            Content = content,
            CloseButtonText = "Close",
            XamlRoot = XamlRoot,
        };
        await dialog.ShowAsync();
    }

    private void OnPlayClick(object sender, RoutedEventArgs e) => _ = viewModel.OpenAsync(artistPaths.ToArray(), scanFolder: false);

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = viewModel.OpenShuffledAsync(artistPaths.ToArray());

    private void OnAlbumClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry album) AlbumOpened?.Invoke(this, album);
    }

    private void OnSongClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LibraryHubEntry song) return;
        var paths = songs.Select(s => s.Paths[0]).ToArray();
        var index = Array.IndexOf(paths, song.Paths[0]);
        _ = viewModel.SetQueuePathsAsync(paths, Math.Max(index, 0));
    }

    private void OnContentSwitchChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AlbumsList is null || SongsList is null) return;
        var showSongs = ContentSwitch.SelectedIndex == 1;
        AlbumsList.Visibility = showSongs ? Visibility.Collapsed : Visibility.Visible;
        SongsList.Visibility = showSongs ? Visibility.Visible : Visibility.Collapsed;
    }
}
