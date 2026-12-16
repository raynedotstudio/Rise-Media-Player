using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Rise.App.Player.Hub;
using Rise.App.Player.Services;
using Rise.Library;

namespace Rise.App.Player;

// Playlist page reached from the Playlists hub. Mirrors the album page: a hero with art and actions, then the tracks.
public sealed partial class HubPlaylistDetailsPage : UserControl
{
    private readonly IContentHubHost viewModel;
    private readonly IPlayerSettings settings;
    private readonly SavedPlaylist playlist;
    private IReadOnlyList<string> paths = [];
    private LibraryHubEntry[] tracks = [];
    private CancellationTokenSource? loadCts;

    internal HubPlaylistDetailsPage(IContentHubHost viewModel, IPlayerSettings settings, SavedPlaylist playlist)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.settings = settings;
        this.playlist = playlist;
        TitleText.Text = playlist.Name;
        ApplyDefaultTextColor();
        PlayButton.Click += OnPlayClick;
        ShuffleButton.Click += OnShuffleClick;
        AddToButton.Flyout = BuildAddToMenu();
        TrackList.ItemClick += OnTrackClick;
        TrackList.RightTapped += OnTrackRightTapped;
        Loaded += (_, _) => viewModel.Run(LoadAsync);
        Unloaded += (_, _) => CancelLoads();
    }

    private async Task LoadAsync()
    {
        paths = await viewModel.LoadPlaylistEntriesAsync(playlist);
        tracks = LibraryHubEntries.FromPaths(paths, viewModel.LibraryIndexer.Items).ToArray();
        TrackList.ItemsSource = tracks;
        EmptyView.IsOpen = tracks.Length == 0;
        var itemText = Strings.Format(tracks.Length == 1 ? "PlaylistDetails_ItemCount_One.Text" : "PlaylistDetails_ItemCount_Many.Text", tracks.Length.ToString(CultureInfo.CurrentCulture));
        StatsText.Text = $"{itemText} \u2022 {LibraryHubRules.RuntimeLabel(TimeSpan.FromTicks(tracks.Sum(t => t.Duration.Ticks)))}";
        await LoadArtAsync();
    }

    // The playlist has no cover of its own, so the first track's album art stands in for it.
    private async Task LoadArtAsync()
    {
        CancelLoads();
        loadCts = new CancellationTokenSource();
        var first = tracks.FirstOrDefault();
        if (first is null) return;

        var cover = await AlbumCardArtwork.LoadAsync(first, settings.CacheAlbumArt).WaitAsync(loadCts.Token);
        if (cover is null) return;

        PlaylistArtImage.Source = LibraryHubController.ToBitmap(cover);
        PlaylistArtPlaceholder.Visibility = Visibility.Collapsed;
    }

    private void CancelLoads()
    {
        loadCts?.Cancel();
        loadCts?.Dispose();
        loadCts = null;
    }

    private void OnPlayClick(object sender, RoutedEventArgs e)
    {
        if (paths.Count > 0) viewModel.Run(() => viewModel.OpenAsync(paths, scanFolder: false));
    }

    private void OnShuffleClick(object sender, RoutedEventArgs e)
    {
        if (paths.Count > 0) viewModel.Run(() => viewModel.OpenShuffledAsync(paths));
    }

    // Play next first, then the shared Add to submenu, the same as the album page.
    private MenuFlyout BuildAddToMenu()
    {
        var flyout = new MenuFlyout();
        flyout.Items.Add(LibraryContextMenu.PlayNextItem(() => viewModel.EnqueuePaths(paths, playNext: true)));
        flyout.Items.Add(new MenuFlyoutSeparator());
        LibraryContextMenu.AddToItems(flyout.Items, playlist.Name, paths, viewModel);
        return flyout;
    }

    private void OnTrackClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LibraryHubEntry song) return;
        var trackPaths = tracks.Select(t => t.Paths[0]).ToArray();
        var index = Array.IndexOf(trackPaths, song.Paths[0]);
        viewModel.Run(() => viewModel.SetQueuePathsAsync(trackPaths, Math.Max(index, 0)));
    }

    private void OnTrackRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (LibraryContextMenu.FindEntry(e.OriginalSource) is not { } entry) return;
        var index = Array.IndexOf(tracks, entry);
        if (index < 0) return;
        LibraryContextMenu.Show(e.OriginalSource, TrackList, e.GetPosition(TrackList), LibraryHubKind.Songs, viewModel, showAlbum: null, showArtist: null, removeFromRecent: null,
            LibraryContextMenu.PlaylistItem(Strings.Get("Menu_MovePlaylistItemUp.Text"), "\uE74A", index > 0, () => Edit(() => viewModel.MovePlaylistEntryAsync(playlist, index, -1))),
            LibraryContextMenu.PlaylistItem(Strings.Get("Menu_MovePlaylistItemDown.Text"), "\uE74B", index < tracks.Length - 1, () => Edit(() => viewModel.MovePlaylistEntryAsync(playlist, index, 1))),
            LibraryContextMenu.PlaylistItem(Strings.Get("Menu_RemoveFromPlaylist.Text"), "\uE74D", enabled: true, () => Edit(() => viewModel.RemovePlaylistEntryAsync(playlist, index))));
    }

    // Applies a playlist edit, then reloads so the list and counts match the file on disk.
    private void Edit(Func<Task> edit) => viewModel.Run(async () =>
    {
        await edit();
        await LoadAsync();
    });

    // With no cover of its own, text follows the app theme so it stays readable in light and dark mode.
    private void ApplyDefaultTextColor()
    {
        if (Application.Current.Resources.TryGetValue("TextFillColorPrimaryBrush", out var resource) && resource is SolidColorBrush brush)
            TextBrush.Color = brush.Color;
        else
            TextBrush.Color = ActualTheme == ElementTheme.Light ? Windows.UI.Color.FromArgb(255, 0x1A, 0x1A, 0x1A) : Windows.UI.Color.FromArgb(255, 0xFF, 0xFF, 0xFF);
    }
}
