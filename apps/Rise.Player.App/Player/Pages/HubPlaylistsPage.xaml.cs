using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Rise.App.Player.Hub;
using Rise.App.Player.Services;
using Rise.Library;

namespace Rise.App.Player;

// View-facing wrapper that exposes display text for the card template.
public sealed record PlaylistCard(PlaylistSummary Summary)
{
    public SavedPlaylist Playlist => Summary.Playlist;

    public string Name => Summary.Name;

    public string TrackCountText => Summary.TrackCount == 1
        ? Strings.Get("Playlists_TrackCount_One.Text")
        : Strings.Format("Playlists_TrackCount_Many.Text", Summary.TrackCount);

    public string RuntimeText => LibraryHubRules.RuntimeLabel(Summary.Duration);
}

public sealed partial class HubPlaylistsPage : UserControl
{
    private readonly IContentHubHost viewModel;
    private bool sortDescending;

    public HubPlaylistsPage(IContentHubHost viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        SortButton.Flyout = BuildSortMenu();
        SortByText.Text = Strings.Get("Hub_Sort_Ascending");
        viewModel.SavedPlaylistsChanged += () => DispatcherQueue.TryEnqueue(Refresh);
        Loaded += (_, _) => Refresh();
    }

    // Raised when a playlist row is opened, so the window can show its details.
    public event EventHandler<SavedPlaylist>? PlaylistOpened;

    private async void Refresh()
    {
        var summaries = await viewModel.LoadPlaylistSummariesAsync();
        var sorted = sortDescending
            ? summaries.OrderByDescending(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            : summaries.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase);
        var cards = sorted.Select(s => new PlaylistCard(s)).ToList();
        PlaylistGrid.ItemsSource = cards;
        EmptyView.IsOpen = cards.Count == 0;
    }

    private async void OnNewPlaylistClick(object sender, RoutedEventArgs e)
    {
        var name = await PlaylistNameDialog.ShowAsync(XamlRoot, Strings.Get("Playlists_NewTitle.Text"), Strings.Get("Playlists_NewCreate.Text"));
        if (name is not null) await viewModel.CreatePlaylistAsync(name, []);
    }

    // The segmented control raises SelectionChanged while it loads, so ignore calls before the grid exists.
    private void OnCardStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PlaylistGrid is null) return;
        PlaylistGrid.ItemTemplate = (DataTemplate)Application.Current.Resources[CardStyleSwitch.SelectedIndex == 1 ? "SharedHorizontalPlaylistCardTemplate" : "SharedPlaylistCardTemplate"];
    }

    private MenuFlyout BuildSortMenu()
    {
        var flyout = new MenuFlyout();
        var ascending = new RadioMenuFlyoutItem { Text = Strings.Get("Hub_Sort_Ascending"), GroupName = "PlaylistSortDirection", IsChecked = !sortDescending };
        ascending.Click += (_, _) => SetSortDescending(false);
        var descending = new RadioMenuFlyoutItem { Text = Strings.Get("Hub_Sort_Descending"), GroupName = "PlaylistSortDirection", IsChecked = sortDescending };
        descending.Click += (_, _) => SetSortDescending(true);
        flyout.Items.Add(ascending);
        flyout.Items.Add(descending);
        return flyout;
    }

    private void SetSortDescending(bool value)
    {
        sortDescending = value;
        SortByText.Text = Strings.Get(value ? "Hub_Sort_Descending" : "Hub_Sort_Ascending");
        Refresh();
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        var path = await viewModel.PickPlaylistToImportAsync();
        if (path is not null) await viewModel.ImportPlaylistAsync(path);
    }

    private async void OnExportQueueClick(object sender, RoutedEventArgs e)
    {
        var path = await viewModel.PickPlaylistSaveLocationAsync(Strings.Get("Playlists_QueueFileName.Text"));
        if (path is not null) await viewModel.ExportQueueAsync(path);
    }

    private void OnPlaylistClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PlaylistCard card) PlaylistOpened?.Invoke(this, card.Playlist);
    }

    // Remove only forgets the reference. The playlist file stays on disk.
    private void OnPlaylistRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (FindPlaylist(e.OriginalSource) is not { } playlist) return;

        var flyout = new MenuFlyout();
        flyout.Items.Add(Item(Strings.Get("Menu_Play.Text"), "\uE768", () => viewModel.Run(() => PlayAsync(playlist))));
        flyout.Items.Add(Item(Strings.Get("Menu_Queue.Text"), "\uE8FD", () => viewModel.Run(() => QueueAsync(playlist))));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(Item(Strings.Get("Menu_RenamePlaylist.Text"), "\uE932", () => viewModel.Run(() => RenameAsync(playlist))));
        flyout.Items.Add(Item(Strings.Get("Menu_ExportPlaylist.Text"), "\uEDE1", () => viewModel.Run(() => ExportAsync(playlist))));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(Item(Strings.Get("Menu_RemovePlaylist.Text"), "\uE74D", () => viewModel.RemoveSavedPlaylist(playlist)));
        flyout.ShowAt(PlaylistGrid, new FlyoutShowOptions { Position = e.GetPosition(PlaylistGrid) });
    }

    private async Task RenameAsync(SavedPlaylist playlist)
    {
        var name = await PlaylistNameDialog.ShowAsync(XamlRoot, Strings.Get("Playlists_RenameTitle.Text"), Strings.Get("Playlists_RenameConfirm.Text"), playlist.Name);
        if (name is not null && name != playlist.Name) viewModel.RenameSavedPlaylist(playlist, name);
    }

    private async Task ExportAsync(SavedPlaylist playlist)
    {
        var path = await viewModel.PickPlaylistSaveLocationAsync(playlist.Name);
        if (path is not null) await viewModel.ExportPlaylistAsync(playlist, path);
    }

    private async Task PlayAsync(SavedPlaylist playlist)
    {
        var paths = await viewModel.LoadPlaylistEntriesAsync(playlist);
        if (paths.Count > 0) await viewModel.OpenAsync(paths, scanFolder: false);
    }

    private async Task QueueAsync(SavedPlaylist playlist)
    {
        var paths = await viewModel.LoadPlaylistEntriesAsync(playlist);
        if (paths.Count > 0) viewModel.EnqueuePaths(paths, playNext: false);
    }

    private static SavedPlaylist? FindPlaylist(object? source)
    {
        for (var current = source as DependencyObject; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement { DataContext: PlaylistCard card }) return card.Playlist;
        }
        return null;
    }

    private static MenuFlyoutItem Item(string text, string glyph, Action onClick)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => onClick();
        return item;
    }
}
