using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Rise.App.Player;

public sealed partial class HubArtistsPage : UserControl
{
    // Raised when an artist card is clicked or its play button is pressed; the host opens the artist page.
    public event EventHandler<LibraryHubEntry>? ArtistOpened;

    private readonly LibraryHubController hub;
    private readonly PlayerViewModel viewModel;
    private bool showArt = true;
    private bool showLogo;
    private bool showTitle = true;
    private bool showTrackCount;
    private bool horizontalCards;

    public HubArtistsPage(PlayerViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        hub = new LibraryHubController(
            viewModel,
            LibraryHubKind.Artists,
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
        ZoomedInList.ContainerContentChanging += OnArtistContainerContentChanging;
        PlayerSettings.InternetArtistArtChanged += OnInternetArtistArtChanged;
        ActualThemeChanged += OnActualThemeChanged;
        Unloaded += (_, _) =>
        {
            PlayerSettings.InternetArtistArtChanged -= OnInternetArtistArtChanged;
            ActualThemeChanged -= OnActualThemeChanged;
        };
        SortButton.Flyout = hub.BuildSortMenu(
            ("Name", LibrarySortField.Title),
            ("Number of tracks", LibrarySortField.TrackCount));
        ViewButton.Flyout = BuildViewMenu();
    }

    private MenuFlyout BuildViewMenu()
    {
        var flyout = new MenuFlyout();

        var show = new MenuFlyoutSubItem { Text = "Show" };
        var art = new ToggleMenuFlyoutItem { Text = "Artist art", IsChecked = showArt };
        var title = new ToggleMenuFlyoutItem { Text = "Name", IsChecked = showTitle };
        var logo = new ToggleMenuFlyoutItem { Text = "Artist logo", IsChecked = showLogo };
        art.Click += (_, _) => OnArtToggle(art);
        title.Click += (_, _) => OnTitleToggle(title);
        logo.Click += (_, _) =>
        {
            showLogo = logo.IsChecked;
            ApplyAllCards();
        };
        show.Items.Add(art);
        show.Items.Add(title);
        show.Items.Add(logo);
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
        var vertical = new RadioMenuFlyoutItem { Text = "Vertical cards", GroupName = "ArtistCardStyle", IsChecked = !horizontalCards };
        var horizontal = new RadioMenuFlyoutItem { Text = "Horizontal cards", GroupName = "ArtistCardStyle", IsChecked = horizontalCards };
        vertical.Click += (_, _) => SetHorizontalCards(false);
        horizontal.Click += (_, _) => SetHorizontalCards(true);
        flyout.Items.Add(vertical);
        flyout.Items.Add(horizontal);
        return flyout;
    }

    private void SetHorizontalCards(bool value)
    {
        horizontalCards = value;
        ZoomedInList.ItemTemplate = (DataTemplate)Resources[value ? "HorizontalArtistCardTemplate" : "ArtistGridViewItemTemplate"];
    }

    // Art and name can't both be off, so the card always has something to show.
    private void OnArtToggle(ToggleMenuFlyoutItem item)
    {
        showArt = item.IsChecked;
        if (!showArt && !showTitle)
        {
            showArt = true;
            item.IsChecked = true;
        }

        ApplyAllCards();
    }

    private void OnTitleToggle(ToggleMenuFlyoutItem item)
    {
        showTitle = item.IsChecked;
        if (!showTitle && !showArt)
        {
            showTitle = true;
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
        // The logo takes the place of the name text when it's on and the artist has one.
        var logoShown = showLogo && entry.Card.Logo is not null;
        entry.Card.ArtVisibility = showArt ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.LogoVisibility = logoShown ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TitleVisibility = showTitle && !logoShown ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TrackCountVisibility = showTrackCount ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.PlaceholderVisibility = showArt && entry.Card.Cover is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEntriesRefreshed(object? sender, System.EventArgs e) => ApplyAllCards();

    // Artist images come from Apple Music (iTunes Search) only when the Internet artist art setting is on.
    private async void OnArtistContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Phase != 0 || args.Item is not LibraryHubEntry entry) return;
        await LoadArtistArtAsync(entry);
    }

    private void OnInternetArtistArtChanged()
    {
        _ = DispatcherQueue.TryEnqueue(async () =>
        {
            if (!PlayerSettings.LoadInternetArtistArt())
            {
                foreach (var entry in hub.Entries)
                {
                    entry.Card.Cover = null;
                    entry.Card.Logo = null;
                    ApplyCardState(entry);
                }
                return;
            }

            await Task.WhenAll(hub.Entries.ToList().Select(LoadArtistArtAsync));
        });
    }

    private async Task LoadArtistArtAsync(LibraryHubEntry entry)
    {
        var photoTask = ArtistCardArtwork.LoadAsync(entry.Title, ArtistArtKind.Photo);
        var logoTask = ArtistCardArtwork.LoadAsync(entry.Title, ArtistArtKind.Logo);
        var photo = await photoTask;
        var logo = await logoTask;
        if (!PlayerSettings.LoadInternetArtistArt()) return;

        if (photo is not null) entry.Card.Cover = new BitmapImage(photo);
        if (logo is not null)
        {
            var tinted = await ArtistLogoTint.ForThemeAsync(logo, IsLightTheme());
            entry.Card.Logo = new BitmapImage(tinted);
        }
        ApplyCardState(entry);
    }

    // Logos are tinted per theme, so they are reloaded when the theme changes.
    private async void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        if (!PlayerSettings.LoadInternetArtistArt()) return;
        await Task.WhenAll(hub.Entries.ToList().Select(LoadArtistArtAsync));
    }

    private bool IsLightTheme() => ActualTheme == ElementTheme.Light;

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = hub.ShuffleAll();

    private void OnPlayAllClick(object sender, RoutedEventArgs e) => _ = hub.PlayAll();

    private void OnAddFolderClick(object sender, RoutedEventArgs e) => viewModel.AddMusicFolderCommand.Execute(null);

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) ArtistOpened?.Invoke(this, entry);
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

    private void OnPlayArtistClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryHubEntry entry }) ArtistOpened?.Invoke(this, entry);
    }
}
