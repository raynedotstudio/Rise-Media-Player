using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Rise.App.Player;

public sealed partial class HubVideosPage : UserControl
{
    private readonly LibraryHubController hub;
    private readonly PlayerViewModel viewModel;

    public HubVideosPage(PlayerViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        hub = new LibraryHubController(
            viewModel,
            LibraryHubKind.Videos,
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
            ("Name", LibrarySortField.Title),
            ("Date created", LibrarySortField.Created),
            ("Date modified", LibrarySortField.Modified),
            ("Length", LibrarySortField.Length));
        ZoomedInList.ContainerContentChanging += OnVideoContainerContentChanging;
    }

    // Thumbnails load as each card is realised, so only visible videos request one.
    private async void OnVideoContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Phase != 0 || args.Item is not LibraryHubEntry entry) return;

        try
        {
            var uri = await VideoThumbnailArtwork.LoadAsync(entry);
            if (uri is null) return;

            entry.Card.Cover = new BitmapImage(uri);
            entry.Card.ArtVisibility = Visibility.Visible;
            entry.Card.PlaceholderVisibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private void OnPlayAllClick(object sender, RoutedEventArgs e) => _ = hub.PlayAll();

    private void OnItemRightTapped(object sender, RightTappedRoutedEventArgs e) =>
        hub.ShowContextMenu(e.OriginalSource, ZoomedInList, e.GetPosition(ZoomedInList), LibraryHubKind.Videos, null, null);

    private void OnAddFolderClick(object sender, RoutedEventArgs e) => viewModel.AddVideoFolderCommand.Execute(null);

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) _ = hub.PlayEntry(entry);
    }

    private void OnPlayVideoClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryHubEntry entry }) _ = hub.PlayEntry(entry);
    }

    private void OnCardPointerEntered(object sender, PointerRoutedEventArgs e) => SetPlayButtonOpacity(sender, 1);

    private void OnCardPointerExited(object sender, PointerRoutedEventArgs e) => SetPlayButtonOpacity(sender, 0);

    private static void SetPlayButtonOpacity(object sender, double opacity)
    {
        if (sender is Grid card && FindPlayButton(card) is { } play) play.Opacity = opacity;
    }

    private static Button? FindPlayButton(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button { Name: "PlayButton" } button) return button;
            if (FindPlayButton(child) is { } nested) return nested;
        }
        return null;
    }
}
