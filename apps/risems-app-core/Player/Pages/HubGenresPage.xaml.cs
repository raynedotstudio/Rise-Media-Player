using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Rise.App.Player;

public sealed partial class HubGenresPage : UserControl
{
    private readonly LibraryHubController hub;
    private readonly PlayerViewModel viewModel;
    private bool showArt = true;
    private bool showTitle = true;
    private bool showTrackCount;
    private bool horizontalCards;

    public HubGenresPage(PlayerViewModel viewModel)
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
            PageTitle,
            EmptyView);
        hub.EntriesRefreshed += OnEntriesRefreshed;
        SortButton.Flyout = hub.BuildSortMenu(
            ("Name", LibrarySortField.Title),
            ("Number of tracks", LibrarySortField.TrackCount));
        ViewButton.Flyout = BuildViewMenu();
    }

    private MenuFlyout BuildViewMenu()
    {
        var flyout = new MenuFlyout();

        var show = new MenuFlyoutSubItem { Text = "Show" };
        var art = new ToggleMenuFlyoutItem { Text = "Genre art", IsChecked = showArt };
        var title = new ToggleMenuFlyoutItem { Text = "Name", IsChecked = showTitle };
        art.Click += (_, _) => OnCoverToggle(art, isArt: true);
        title.Click += (_, _) => OnCoverToggle(title, isArt: false);
        show.Items.Add(art);
        show.Items.Add(title);
        show.Items.Add(new MenuFlyoutSeparator());
        var tracks = new ToggleMenuFlyoutItem { Text = "Number of tracks", IsChecked = showTrackCount };
        tracks.Click += (_, _) =>
        {
            showTrackCount = tracks.IsChecked;
            ApplyAllCards();
        };
        show.Items.Add(tracks);
        flyout.Items.Add(show);

        flyout.Items.Add(new MenuFlyoutSeparator());
        var vertical = new RadioMenuFlyoutItem { Text = "Vertical cards", GroupName = "GenreCardStyle", IsChecked = !horizontalCards };
        var horizontal = new RadioMenuFlyoutItem { Text = "Horizontal cards", GroupName = "GenreCardStyle", IsChecked = horizontalCards };
        vertical.Click += (_, _) => SetHorizontalCards(false);
        horizontal.Click += (_, _) => SetHorizontalCards(true);
        flyout.Items.Add(vertical);
        flyout.Items.Add(horizontal);
        return flyout;
    }

    private void SetHorizontalCards(bool value)
    {
        horizontalCards = value;
        ZoomedInList.ItemTemplate = (DataTemplate)Resources[value ? "HorizontalGenreCardTemplate" : "GenreGridViewItemTemplate"];
    }

    // Art and name can both be on, but turning off the last one is blocked.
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

    private void ApplyAllCards()
    {
        foreach (var entry in hub.Entries) ApplyCardState(entry);
    }

    private void ApplyCardState(LibraryHubEntry entry)
    {
        entry.Card.ArtVisibility = showArt ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TitleVisibility = showTitle ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TrackCountVisibility = showTrackCount ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEntriesRefreshed(object? sender, System.EventArgs e) => ApplyAllCards();

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = hub.ShuffleAll();

    private void OnPlayAllClick(object sender, RoutedEventArgs e) => _ = hub.PlayAll();

    private void OnAddFolderClick(object sender, RoutedEventArgs e) => viewModel.AddMusicFolderCommand.Execute(null);

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) _ = hub.PlayEntry(entry);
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

    private void OnPlayGenreClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryHubEntry entry }) _ = hub.PlayEntry(entry);
    }
}
