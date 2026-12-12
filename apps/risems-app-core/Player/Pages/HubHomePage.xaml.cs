using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Rise.App.Player;

public sealed partial class HubHomePage : UserControl
{
    private readonly PlayerViewModel viewModel;
    private readonly List<LibraryHubEntry> cards = new();
    private readonly HashSet<LibraryHubEntry> videoCards = new();
    private bool showArt = true;
    private bool showTitle = true;
    private string sortField = "Recent";

    public HubHomePage(PlayerViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;

        OpenSplitButton.Flyout = BuildOpenMenu();
        SortButton.Flyout = BuildSortMenu();
        ViewButton.Flyout = BuildViewMenu();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Unloaded += (_, _) => viewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    // Reloads the recent list each time the page is shown, so it always matches the store.
    public void Refresh()
    {
        viewModel.RefreshRecentlyPlayed();
        RebuildCards();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerViewModel.RecentlyPlayed) or nameof(PlayerViewModel.HasRecentlyPlayed))
            RebuildCards();
    }

    private void RebuildCards()
    {
        cards.Clear();
        videoCards.Clear();
        foreach (var item in viewModel.RecentlyPlayed)
        {
            var card = CreateCard(item);
            cards.Add(card);
            if (item.IsVideo) videoCards.Add(card);
        }

        ApplySort();
        foreach (var card in cards) ApplyCardState(card);

        EmptyView.IsOpen = cards.Count == 0;
        ClearRecentButton.IsEnabled = cards.Count > 0;
    }

    // The store keeps recent items newest first, so Recent keeps that order. Title and Artist sort the cards.
    private void ApplySort()
    {
        IEnumerable<LibraryHubEntry> ordered = sortField switch
        {
            "Title" => cards.OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase),
            "Artist" => cards.OrderBy(c => c.Artist, StringComparer.CurrentCultureIgnoreCase),
            _ => cards,
        };
        RecentList.ItemsSource = ordered.ToArray();
        SortByText.Text = sortField;
    }

    private LibraryHubEntry CreateCard(RecentlyPlayedItem item)
    {
        var entry = new LibraryHubEntry
        {
            Title = item.Title,
            Artist = item.Artist,
            Album = item.Album,
            Paths = new[] { item.Path },
        };
        entry.PlayCommand = new RelayCommand(() => _ = viewModel.OpenRecentAsync(item));
        entry.OpenCommand = new RelayCommand(() => _ = viewModel.OpenRecentAsync(item));
        return entry;
    }

    private void ApplyCardState(LibraryHubEntry entry)
    {
        entry.Card.ArtVisibility = showArt ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.PlaceholderVisibility = showArt && entry.Card.Cover is null ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.TitleVisibility = showTitle ? Visibility.Visible : Visibility.Collapsed;
        entry.Card.DetailsVisibility = Visibility.Visible;
    }

    // Covers load as each card is realised. Video items use a frame from the file, audio items use album art.
    private async void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Phase != 0 || args.Item is not LibraryHubEntry entry) return;

        if (args.ItemContainer is { Tag: null } container)
        {
            container.Tag = true;
            LibraryHubController.AttachCardHover(container);
        }

        var uri = videoCards.Contains(entry)
            ? await VideoThumbnailArtwork.LoadAsync(entry)
            : await AlbumCardArtwork.LoadAsync(entry);
        if (uri is null) return;

        entry.Card.Cover = new BitmapImage(uri);
        ApplyCardState(entry);
    }

    private MenuFlyout BuildOpenMenu()
    {
        var flyout = new MenuFlyout();
        flyout.Items.Add(CreateCommandItem("Open files", "\uEA69", viewModel.OpenFilesCommand));
        flyout.Items.Add(CreateCommandItem("Open folder", "\uE838", viewModel.OpenFolderCommand));
        flyout.Items.Add(CreateCommandItem("Open URL", "\uE774", viewModel.RequestStreamCommand));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(CreateCommandItem("Audio CD", "\uF414", viewModel.OpenAudioCdCommand));
        flyout.Items.Add(CreateCommandItem("DVD", "\uE958", viewModel.OpenDvdCommand));
        flyout.Opening += (_, _) => viewModel.RefreshDiscAvailability();
        return flyout;
    }

    private static MenuFlyoutItem CreateCommandItem(string text, string glyph, System.Windows.Input.ICommand command) =>
        new()
        {
            Text = text,
            Icon = new FontIcon { Glyph = glyph },
            Command = command,
        };

    private MenuFlyout BuildSortMenu()
    {
        var flyout = new MenuFlyout();
        flyout.Items.Add(CreateSortItem("Recent"));
        flyout.Items.Add(CreateSortItem("Title"));
        flyout.Items.Add(CreateSortItem("Artist"));
        return flyout;
    }

    private MenuFlyoutItem CreateSortItem(string field)
    {
        var item = new MenuFlyoutItem { Text = field };
        item.Click += (_, _) =>
        {
            sortField = field;
            ApplySort();
        };
        return item;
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
        return flyout;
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

        foreach (var card in cards) ApplyCardState(card);
    }

    private void OnCardStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RecentList is null) return;
        var horizontal = CardStyleSwitch.SelectedIndex == 1;
        RecentList.ItemTemplate = (DataTemplate)Application.Current.Resources[horizontal ? "SharedHorizontalAlbumCardTemplate" : "SharedAlbumCardTemplate"];
    }

    private void OnOpenClick(SplitButton sender, SplitButtonClickEventArgs args) => _ = viewModel.OpenFilesCommand.ExecuteAsync(null);

    private void OnClearRecentClick(object sender, RoutedEventArgs e) => viewModel.ClearRecentlyPlayed();

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) entry.OpenCommand?.Execute(null);
    }
}
