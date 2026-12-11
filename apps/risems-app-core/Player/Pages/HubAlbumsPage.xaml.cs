using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Rise.App.Player;

public sealed partial class HubAlbumsPage : UserControl
{
    // Raised when an album card is clicked; the host opens the album page.
    public event EventHandler<LibraryHubEntry>? AlbumOpened;

    // Raised by the album menu's Show artist item with the artist name.
    public event EventHandler<string>? ArtistNameOpened;

    private readonly LibraryHubController hub;
    private readonly PlayerViewModel viewModel;
    private bool showArt = true;
    private bool showTitle = true;
    private bool showTrackCount;
    private bool showRuntime;
    private bool showYear;
    private bool showRating;
    private bool horizontalCards;

    public HubAlbumsPage(PlayerViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        hub = new LibraryHubController(
            viewModel,
            LibraryHubKind.Albums,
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
        hub.EntriesRefreshed += OnEntriesRefreshed;
        ZoomedInList.ContainerContentChanging += OnAlbumContainerContentChanging;
        SortButton.Flyout = hub.BuildSortMenu(
            ("Title", LibrarySortField.Title),
            ("Main artist", LibrarySortField.Artist),
            ("Genre", LibrarySortField.Genre),
            ("Number of tracks", LibrarySortField.TrackCount),
            ("Release year", LibrarySortField.Year),
            ("Date added", LibrarySortField.Created));
        ViewButton.Flyout = BuildViewMenu();
    }

    private MenuFlyout BuildViewMenu()
    {
        var flyout = new MenuFlyout();

        var art = new ToggleMenuFlyoutItem { Text = "Album art", IsChecked = showArt };
        var title = new ToggleMenuFlyoutItem { Text = "Title", IsChecked = showTitle };
        art.Click += (_, _) => OnCoverToggle(art, isArt: true);
        title.Click += (_, _) => OnCoverToggle(title, isArt: false);
        flyout.Items.Add(art);
        flyout.Items.Add(title);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(CreateDetailToggle("Number of tracks", () => showTrackCount, value => showTrackCount = value));
        flyout.Items.Add(CreateDetailToggle("Runtime", () => showRuntime, value => showRuntime = value));
        flyout.Items.Add(CreateDetailToggle("Release year", () => showYear, value => showYear = value));
        flyout.Items.Add(CreateDetailToggle("Rating", () => showRating, value => showRating = value));
        return flyout;
    }

    // Switches the album card layout. Horizontal cards are a row with art on the left and details beside it.
    private void SetHorizontalCards(bool value)
    {
        horizontalCards = value;
        ZoomedInList.ItemTemplate = (DataTemplate)Application.Current.Resources[value ? "SharedHorizontalAlbumCardTemplate" : "SharedAlbumCardTemplate"];
    }

    // The segmented control raises SelectionChanged while it is loading, so ignore calls before the list exists.
    private void OnCardStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ZoomedInList is null) return;
        SetHorizontalCards(CardStyleSwitch.SelectedIndex == 1);
    }

    // Art and title can both be on, but turning off the last one is blocked.
    private void OnCoverToggle(ToggleMenuFlyoutItem item, bool isArt)
    {
        if (isArt) showArt = item.IsChecked;
        else showTitle = item.IsChecked;

        if (!showArt && !showTitle)
        {
            if (isArt) showArt = true;
            else showTitle = true;
            item.IsChecked = true;
        }

        ApplyAllCards();
    }

    private ToggleMenuFlyoutItem CreateDetailToggle(string text, Func<bool> get, Action<bool> set)
    {
        var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = get() };
        item.Click += (_, _) =>
        {
            set(item.IsChecked);
            ApplyAllCards();
        };
        return item;
    }

    private void ApplyAllCards()
    {
        foreach (var entry in hub.Entries) ApplyCardState(entry);
    }

    // Sets which card parts are visible for one album, from the View menu state.
    private void ApplyCardState(LibraryHubEntry entry)
    {
        entry.Card.ArtVisibility = showArt ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.PlaceholderVisibility = showArt && entry.Card.Cover is null ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TitleVisibility = showTitle ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TrackCountVisibility = showTrackCount ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.RuntimeVisibility = showRuntime ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.YearVisibility = showYear ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.RatingVisibility = showRating ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.DetailsVisibility = Visibility.Visible;
    }

    private void OnEntriesRefreshed(object? sender, System.EventArgs e)
    {
        foreach (var entry in hub.Entries)
        {
            AttachCommands(entry);
            ApplyCardState(entry);
        }
    }

    private void AttachCommands(LibraryHubEntry entry)
    {
        entry.PlayCommand ??= new RelayCommand(() => _ = hub.PlayEntry(entry));
        entry.OpenCommand ??= new RelayCommand(() => AlbumOpened?.Invoke(this, entry));
    }

    // Covers load for each album as its card is realised, so only visible albums decode art.
    private async void OnAlbumContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Phase != 0 || args.Item is not LibraryHubEntry entry) return;

        AttachCommands(entry);
        if (args.ItemContainer is { Tag: null } container)
        {
            container.Tag = true;
            LibraryHubController.AttachCardHover(container);
        }

        var uri = await AlbumCardArtwork.LoadAsync(entry);
        if (uri is null) return;

        entry.Card.Cover = new BitmapImage(uri);
        ApplyCardState(entry);
    }

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = hub.ShuffleAll();

    private void OnPlayAllClick(object sender, RoutedEventArgs e) => _ = hub.PlayAll();

    private void OnAddFolderClick(object sender, RoutedEventArgs e) => viewModel.AddMusicFolderCommand.Execute(null);

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) AlbumOpened?.Invoke(this, entry);
    }

    private void OnItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        hub.ShowContextMenu(e.OriginalSource, ZoomedInList, e.GetPosition(ZoomedInList), LibraryHubKind.Albums, null, name => ArtistNameOpened?.Invoke(this, name));
    }
}


