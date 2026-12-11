using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Rise.App.Player;

public sealed partial class HubSongsPage : UserControl
{
    private readonly LibraryHubController hub;
    private readonly PlayerViewModel viewModel;

    public HubSongsPage(PlayerViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        hub = new LibraryHubController(
            viewModel,
            LibraryHubKind.Songs,
            LibrarySortField.Title,
            this,
            Zoom,
            ZoomedInList,
            ZoomedOutList,
            CommandBar,
            IndexingRing,
            SortByText,
            PageTitle,
            EmptyView);
        SortButton.Flyout = hub.BuildSortMenu(
            ("Title", LibrarySortField.Title),
            ("Album", LibrarySortField.Album),
            ("Main artist", LibrarySortField.Artist),
            ("Genre", LibrarySortField.Genre),
            ("Release year", LibrarySortField.Year),
            ("Date added", LibrarySortField.Created));
    }

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = hub.ShuffleAll();

    private void OnPlayAllClick(object sender, RoutedEventArgs e) => _ = hub.PlayAll();

    private void OnAddFolderClick(object sender, RoutedEventArgs e) => viewModel.AddMusicFolderCommand.Execute(null);

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) _ = hub.PlayEntry(entry);
    }

    // Raised by the song menu's Show album and Show artist items.
    public event EventHandler<string>? AlbumNameOpened;
    public event EventHandler<string>? ArtistNameOpened;

    private void OnItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        hub.ShowContextMenu(e.OriginalSource, ZoomedInList, e.GetPosition(ZoomedInList), LibraryHubKind.Songs,
            album => AlbumNameOpened?.Invoke(this, album),
            artist => ArtistNameOpened?.Invoke(this, artist));
    }
}
