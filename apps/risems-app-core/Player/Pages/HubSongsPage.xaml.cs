using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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
        ZoomedInList.ContainerContentChanging += OnSongContainerContentChanging;
    }

    // Alternating row background, as in Screenbox's AlternatingListViewBehavior.
    private void OnSongContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Phase != 0 || args.ItemContainer is not ListViewItem container) return;
        container.Background = args.ItemIndex % 2 == 0
            ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"]
            : null;
    }

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = hub.ShuffleAll();

    private void OnPlayAllClick(object sender, RoutedEventArgs e) => _ = hub.PlayAll();

    private void OnAddFolderClick(object sender, RoutedEventArgs e) => viewModel.AddMusicFolderCommand.Execute(null);

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) _ = hub.PlayEntry(entry);
    }
}
