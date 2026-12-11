using System;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using CommunityToolkit.Mvvm.Input;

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
        hub.EntriesRefreshed += OnEntriesRefreshed;
    }

    private void OnEntriesRefreshed(object? sender, EventArgs e)
    {
        foreach (var entry in hub.Entries) entry.PlayCommand ??= new RelayCommand(() => _ = hub.PlayEntry(entry));
    }

    // Thumbnails load as each card is realised, so only visible videos request one.
    private async void OnVideoContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Phase != 0 || args.Item is not LibraryHubEntry entry) return;
        if (args.ItemContainer is { Tag: null } container)
        {
            container.Tag = true;
            LibraryHubController.AttachCardHover(container);
        }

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

    }
