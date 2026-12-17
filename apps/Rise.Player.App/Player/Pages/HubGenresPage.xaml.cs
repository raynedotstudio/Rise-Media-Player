using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Rise.Library;
using Rise.App.Player.Hub;
using Rise.App.Player.Services;

namespace Rise.App.Player;

public sealed partial class HubGenresPage : UserControl, IHubEmptyAware
{
    private readonly LibraryHubController hub;
    private readonly IContentHubHost viewModel;
    private bool showArt = true;
    private bool showTitle = true;
    private bool showTrackCount;
    private bool horizontalCards;
    private LibraryCardSize cardSize = LibraryCardSize.Medium;

    public bool IsLibraryEmpty => hub.IsEmpty;
    public event EventHandler? EmptyStateChanged { add => hub.EmptyStateChanged += value; remove => hub.EmptyStateChanged -= value; }

    public HubGenresPage(IContentHubHost viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        hub = new LibraryHubController(
            viewModel,
            LibraryHubKind.Genres,
            LibrarySortField.Title,
            this,
            Zoom,
            ZoomedInList,
            ZoomedOutList,
            CommandBar,
            IndexingRing,
            SortByText,
            emptyView: EmptyView);
        hub.EntriesRefreshed += OnEntriesRefreshed;
        SortButton.Flyout = hub.BuildSortMenu(
            (Strings.Get("Hub_Sort_Name"), LibrarySortField.Title),
            (Strings.Get("Hub_Sort_NumberOfTracks"), LibrarySortField.TrackCount));
        ViewButton.Flyout = BuildViewMenu();
    }

    private MenuFlyout BuildViewMenu()
    {
        var flyout = new MenuFlyout();

        var art = LibraryHubController.CreateDetailToggle(Strings.Get("Hub_Toggle_GenreArt"), showArt, value => showArt = value, ApplyAllCards, () => showTitle);
        var title = LibraryHubController.CreateDetailToggle(Strings.Get("Hub_Toggle_Title"), showTitle, value => showTitle = value, ApplyAllCards, () => showArt);
        flyout.Items.Add(art);
        flyout.Items.Add(title);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(LibraryHubController.CreateDetailToggle(Strings.Get("Hub_Toggle_NumberOfTracks"), showTrackCount, value => showTrackCount = value, ApplyAllCards));
        LibraryHubController.AddCardSizeOptions(flyout, () => cardSize, value => { cardSize = value; ApplyAllCards(); });

        return flyout;
    }

    private void SetHorizontalCards(bool value)
    {
        horizontalCards = value;
        ZoomedInList.ItemTemplate = (DataTemplate)Resources[value ? "HorizontalGenreCardTemplate" : "GenreGridViewItemTemplate"];
    }

    // The segmented control raises SelectionChanged while it is loading, so ignore calls before the list exists.
    private void OnCardStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ZoomedInList is null) return;
        SetHorizontalCards(CardStyleSwitch.SelectedIndex == 1);
    }

    private void ApplyAllCards()
    {
        foreach (var entry in hub.Entries) ApplyCardState(entry);
    }

    private void ApplyCardState(LibraryHubEntry entry)
    {
        entry.Card.SetSize(cardSize);
        entry.Card.ArtVisibility = showArt ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TitleVisibility = showTitle ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TrackCountVisibility = showTrackCount ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEntriesRefreshed(object? sender, System.EventArgs e) => ApplyAllCards();

    private void OnShuffleClick(object sender, RoutedEventArgs e) => hub.ShuffleAll();

    private void OnPlayAllClick(object sender, RoutedEventArgs e) => hub.PlayAll();

    private void OnAddFolderClick(object sender, RoutedEventArgs e) => viewModel.AddFolderCommand.Execute(null);

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) hub.PlayEntry(entry);
    }

    private void OnCardPointerEntered(object sender, PointerRoutedEventArgs e) => LibraryHubController.SetPlayButtonOpacity(sender, 1);

    private void OnCardPointerExited(object sender, PointerRoutedEventArgs e) => LibraryHubController.SetPlayButtonOpacity(sender, 0);

    private void OnPlayGenreClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryHubEntry entry }) hub.PlayEntry(entry);
    }
}
