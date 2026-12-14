using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Rise.App.Player.Hub;
using Rise.Library;
using Rise.App.Player.Services;

namespace Rise.App.Player;

public sealed partial class HubHomePage : UserControl
{
    private enum RecentSort
    {
        Recent,
        Title,
        Artist,
    }

    private readonly IContentHubHost viewModel;
    private readonly IPlayerSettings settings;
    private readonly List<LibraryHubEntry> cards = new();
    private readonly HashSet<LibraryHubEntry> videoCards = new();
    private bool showArt = true;
    private bool showTitle = true;
    private RecentSort sortField = RecentSort.Recent;
    private MenuFlyoutItem? audioCdOpenItem;
    private MenuFlyoutItem? dvdOpenItem;

    internal HubHomePage(IContentHubHost viewModel, IPlayerSettings settings)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.settings = settings;

        OpenSplitButton.Flyout = BuildOpenMenu();
        SortButton.Flyout = BuildSortMenu();
        ViewButton.Flyout = BuildViewMenu();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        LibraryHiddenStore.Changed += OnHiddenItemsChanged;
        Unloaded += (_, _) =>
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            LibraryHiddenStore.Changed -= OnHiddenItemsChanged;
        };
    }

    // Reloads the recent list each time the page is shown, so it always matches the store.
    public void Refresh()
    {
        viewModel.RefreshRecentlyPlayed();
        RebuildCards();
    }

    private void OnHiddenItemsChanged(object? sender, EventArgs e) => Refresh();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IContentHubHost.RecentlyPlayed) or nameof(IContentHubHost.HasRecentlyPlayed))
            RebuildCards();
        else if (e.PropertyName == nameof(IContentHubHost.HasAudioCd) && audioCdOpenItem != null)
            audioCdOpenItem.Visibility = viewModel.HasAudioCd ? Visibility.Visible : Visibility.Collapsed;
        else if (e.PropertyName == nameof(IContentHubHost.HasDvd) && dvdOpenItem != null)
            dvdOpenItem.Visibility = viewModel.HasDvd ? Visibility.Visible : Visibility.Collapsed;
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
            RecentSort.Title => cards.OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase),
            RecentSort.Artist => cards.OrderBy(c => c.Artist, StringComparer.CurrentCultureIgnoreCase),
            _ => cards,
        };
        RecentList.ItemsSource = ordered.ToArray();
        SortByText.Text = SortLabel(sortField);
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
        entry.PlayCommand = new RelayCommand(() => viewModel.Run(() => viewModel.OpenRecentAsync(item)));
        entry.OpenCommand = new RelayCommand(() => viewModel.Run(() => viewModel.OpenRecentAsync(item)));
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
    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!LibraryHubController.PrepareCard(args) || args.Item is not LibraryHubEntry entry) return;
        viewModel.Run(() => LoadCoverAsync(entry));
    }

    private async Task LoadCoverAsync(LibraryHubEntry entry)
    {
        var uri = videoCards.Contains(entry)
            ? await VideoThumbnailArtwork.LoadAsync(entry, settings.CacheVideoThumbnails)
            : await AlbumCardArtwork.LoadAsync(entry, settings.CacheAlbumArt);
        if (uri is null) return;

        LibraryHubController.ApplyCover(entry.Card, uri);
        ApplyCardState(entry);
    }

    private MenuFlyout BuildOpenMenu()
    {
        var flyout = new MenuFlyout();
        flyout.Items.Add(CreateCommandItem(Strings.Get("Hub_Home_Menu_OpenFiles"), "\uEA69", viewModel.OpenFilesCommand));
        flyout.Items.Add(CreateCommandItem(Strings.Get("Hub_Home_Menu_OpenFolder"), "\uE838", viewModel.OpenFolderCommand));
        flyout.Items.Add(CreateCommandItem(Strings.Get("Hub_Home_Menu_OpenUrl"), "\uE774", viewModel.RequestStreamCommand));
        flyout.Items.Add(new MenuFlyoutSeparator());
        audioCdOpenItem = CreateCommandItem(Strings.Get("Hub_Home_Menu_AudioCd"), "\uF414", viewModel.OpenAudioCdCommand);
        dvdOpenItem = CreateCommandItem(Strings.Get("Hub_Home_Menu_Dvd"), "\uE958", viewModel.OpenDvdCommand);
        audioCdOpenItem.Visibility = viewModel.HasAudioCd ? Visibility.Visible : Visibility.Collapsed;
        dvdOpenItem.Visibility = viewModel.HasDvd ? Visibility.Visible : Visibility.Collapsed;
        flyout.Items.Add(audioCdOpenItem);
        flyout.Items.Add(dvdOpenItem);
        flyout.Opening += (_, _) => _ = viewModel.RefreshDiscAvailabilityAsync();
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
        flyout.Items.Add(CreateSortItem(RecentSort.Recent));
        flyout.Items.Add(CreateSortItem(RecentSort.Title));
        flyout.Items.Add(CreateSortItem(RecentSort.Artist));
        return flyout;
    }

    private static string SortLabel(RecentSort field) => field switch
    {
        RecentSort.Title => Strings.Get("Hub_Sort_Title"),
        RecentSort.Artist => Strings.Get("Hub_Sort_MainArtist"),
        _ => Strings.Get("Hub_Home_Sort_Recent"),
    };

    private MenuFlyoutItem CreateSortItem(RecentSort field)
    {
        var item = new MenuFlyoutItem { Text = SortLabel(field) };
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
        flyout.Items.Add(LibraryHubController.CreateDetailToggle(Strings.Get("Hub_Toggle_AlbumArt"), showArt, value => showArt = value, ApplyAllCards, () => showTitle));
        flyout.Items.Add(LibraryHubController.CreateDetailToggle(Strings.Get("Hub_Toggle_Title"), showTitle, value => showTitle = value, ApplyAllCards, () => showArt));
        return flyout;
    }

    private void ApplyAllCards()
    {
        foreach (var card in cards) ApplyCardState(card);
    }

    private void OnCardStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RecentList is null) return;
        var horizontal = CardStyleSwitch.SelectedIndex == 1;
        RecentList.ItemTemplate = (DataTemplate)Application.Current.Resources[horizontal ? "SharedHorizontalAlbumCardTemplate" : "SharedAlbumCardTemplate"];
    }

    private void OnOpenClick(SplitButton sender, SplitButtonClickEventArgs args) => viewModel.OpenFilesCommand.Execute(null);

    private void OnClearRecentClick(object sender, RoutedEventArgs e) => viewModel.ClearRecentlyPlayed();

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryHubEntry entry) entry.OpenCommand?.Execute(null);
    }

    private void OnRecentRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement { DataContext: LibraryHubEntry entry }) return;
        var kind = videoCards.Contains(entry) ? LibraryHubKind.Videos : LibraryHubKind.Songs;
        var recentItem = viewModel.RecentlyPlayed.FirstOrDefault(item => item.Path == entry.Paths[0]);
        var removeRecent = new MenuFlyoutItem
        {
            Text = Strings.Get("Menu_RemoveFromRecent.Text"),
            Icon = new FontIcon { Glyph = "\uE74D" },
        };
        removeRecent.Click += (_, _) =>
        {
            if (recentItem is not null) viewModel.RemoveRecentlyPlayed(recentItem);
        };
        LibraryContextMenu.Show(e.OriginalSource, RecentList, e.GetPosition(RecentList), kind, viewModel, null, null, removeRecent);
    }
}
