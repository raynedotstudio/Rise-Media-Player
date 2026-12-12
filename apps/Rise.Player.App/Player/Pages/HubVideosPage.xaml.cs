using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Rise.Library;
using Rise.App.Player.Hub;
using Rise.App.Player.Services;

namespace Rise.App.Player;

public sealed partial class HubVideosPage : UserControl
{
    private readonly LibraryHubController hub;
    private readonly IContentHubHost viewModel;
    private readonly IPlayerSettings settings;

    internal HubVideosPage(IContentHubHost viewModel, IPlayerSettings settings)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.settings = settings;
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
            EmptyView);
        SortButton.Flyout = hub.BuildSortMenu(
            (Strings.Get("Hub_Sort_Name"), LibrarySortField.Title),
            (Strings.Get("Hub_Sort_DateCreated"), LibrarySortField.Created),
            (Strings.Get("Hub_Sort_DateModified"), LibrarySortField.Modified),
            (Strings.Get("Hub_Sort_Length"), LibrarySortField.Length));
        ZoomedInList.ContainerContentChanging += OnVideoContainerContentChanging;
    }

    // Thumbnails load as each card is realised, so only visible videos request one.
    private void OnVideoContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!LibraryHubController.PrepareCard(args) || args.Item is not LibraryHubEntry entry) return;
        _ = LoadThumbnailAsync(entry);
    }

    // A missing thumbnail leaves the placeholder in place, so failures here are logged rather than shown.
    private async Task LoadThumbnailAsync(LibraryHubEntry entry)
    {
        try
        {
            var uri = await VideoThumbnailArtwork.LoadAsync(entry, settings.CacheVideoThumbnails);
            if (uri is null) return;

            LibraryHubController.ApplyCover(entry.Card, uri);
            entry.Card.ArtVisibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private void OnPlayAllClick(object sender, RoutedEventArgs e) => hub.PlayAll();

    private void OnItemRightTapped(object sender, RightTappedRoutedEventArgs e) =>
        hub.ShowContextMenu(e.OriginalSource, ZoomedInList, e.GetPosition(ZoomedInList), LibraryHubKind.Videos, null, null);

    private void OnAddFolderClick(object sender, RoutedEventArgs e) => viewModel.AddVideoFolderCommand.Execute(null);

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) hub.PlayEntry(entry);
    }
}
