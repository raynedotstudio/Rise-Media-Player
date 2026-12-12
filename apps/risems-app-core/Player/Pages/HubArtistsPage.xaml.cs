using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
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

    // Raised by the artist menu's Artist info item with the artist name.
    public event EventHandler<string>? ArtistNameOpened;

    // Raised by the right-click menu's Artist info item, so the hub opens that artist scrolled to its info section.
    public event EventHandler<string>? ArtistInfoRequested;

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
        flyout.Items.Add(art);
        flyout.Items.Add(title);
        flyout.Items.Add(logo);
        flyout.Items.Add(new MenuFlyoutSeparator());
        var tracks = new ToggleMenuFlyoutItem { Text = "Number of tracks", IsChecked = showTrackCount };
        tracks.Click += (_, _) =>
        {
            showTrackCount = tracks.IsChecked;
            ApplyAllCards();
        };
        flyout.Items.Add(tracks);

        return flyout;
    }

    private void SetHorizontalCards(bool value)
    {
        horizontalCards = value;
        ZoomedInList.ItemTemplate = (DataTemplate)Application.Current.Resources[value ? "SharedHorizontalArtistCardTemplate" : "SharedArtistCardTemplate"];
    }

    // The segmented control raises SelectionChanged while it is loading, so ignore calls before the list exists.
    private void OnCardStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ZoomedInList is null) return;
        SetHorizontalCards(CardStyleSwitch.SelectedIndex == 1);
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
        var artShown = showArt && PlayerSettings.LoadInternetArtistArt();
        entry.Card.ArtVisibility = showArt ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.ArtContainerVisibility = artShown ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.LogoVisibility = logoShown ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TitleVisibility = showTitle && !logoShown ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TrackCountVisibility = showTrackCount ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.PlaceholderVisibility = showArt && entry.Card.Cover is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnEntriesRefreshed(object? sender, System.EventArgs e)
    {
        foreach (var entry in hub.Entries) AttachCommands(entry);
        ApplyAllCards();
    }

    private void AttachCommands(LibraryHubEntry entry)
    {
        entry.PlayCommand ??= new RelayCommand(() => ArtistOpened?.Invoke(this, entry));
        entry.OpenCommand ??= new RelayCommand(() => ArtistOpened?.Invoke(this, entry));
    }

    // Artist images come from Apple Music (iTunes Search) only when the Internet artist art setting is on.
    private async void OnArtistContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Phase != 0 || args.Item is not LibraryHubEntry entry) return;
        AttachCommands(entry);
        ApplyCardState(entry);
        if (args.ItemContainer is { Tag: null } container)
        {
            container.Tag = true;
            LibraryHubController.AttachCardHover(container);
        }

        await LoadArtistArtAsync(entry);
    }

    private void OnInternetArtistArtChanged()
    {
        _ = DispatcherQueue.TryEnqueue(() =>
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

            foreach (var entry in hub.Entries) ApplyCardState(entry);

            _ = Task.WhenAll(hub.Entries.ToList().Select(LoadArtistArtAsync));
        });
    }

    private async Task LoadArtistArtAsync(LibraryHubEntry entry)
    {
        try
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
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    // Logos are tinted per theme, so they are reloaded when the theme changes.
    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        if (!PlayerSettings.LoadInternetArtistArt()) return;
        _ = Task.WhenAll(hub.Entries.ToList().Select(LoadArtistArtAsync));
    }

    private bool IsLightTheme() => ActualTheme == ElementTheme.Light;

    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = hub.ShuffleAll();

    private void OnPlayAllClick(object sender, RoutedEventArgs e) => _ = hub.PlayAll();

    private void OnAddFolderClick(object sender, RoutedEventArgs e) => viewModel.AddMusicFolderCommand.Execute(null);

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) ArtistOpened?.Invoke(this, entry);
    }

    private void OnItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        hub.ShowContextMenu(e.OriginalSource, ZoomedInList, e.GetPosition(ZoomedInList), LibraryHubKind.Artists, null, name => ArtistInfoRequested?.Invoke(this, name));
    }

}
