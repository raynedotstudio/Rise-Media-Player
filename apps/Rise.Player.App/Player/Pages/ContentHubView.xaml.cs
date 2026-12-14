using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Linq;
using Rise.Library;
using Rise.App.Player.Hub;
using Rise.App.Player.Services;
using Rise.App.Player.ViewModels;

namespace Rise.App.Player;

// Hosted by ShellWindow, which owns the window chrome, backdrop and the shared PlayerViewModel.
public sealed partial class ContentHubView : UserControl
{
    private const double MinPaneWidth = 160;
    private const double MaxPaneWidth = 420;
    private const double DefaultPaneWidth = 320;

    private readonly PlayerViewModel playerViewModel;
    private readonly IContentHubHost viewModel;
    private readonly IPlayerSettings hubSettings;
    private readonly Action<ElementTheme> onThemeChanged;
    private SettingsView? settingsView;
    private HubSongsPage? hubSongsPage;
    private HubSearchPage? hubSearchPage;
    private HubAlbumsPage? hubAlbumsPage;
    private HubHomePage? hubHomePage;
    private HubArtistsPage? hubArtistsPage;
    private ElementTheme userTheme = ElementTheme.Default;
    private ElementTheme requestedArtworkTheme = ElementTheme.Default;
    private bool adaptiveThemeRequested;
    private readonly Stack<UserControl> hubBackStack = new();
    private const double PaddingAnimationMilliseconds = 200;
    private Thickness paddingFrom;
    private Thickness paddingTo;
    private DateTime paddingStarted;
    private readonly HubMediaBar hubMediaBar;
    private HubGenresPage? hubGenresPage;
    private HubVideosPage? hubVideosPage;
    private HubPlaylistsPage? hubPlaylistsPage;
    private List<SidebarSection> layout = new();
    private double paneWidth = DefaultPaneWidth;
    private double dragStartWidth = DefaultPaneWidth;

    internal ContentHubView(PlayerViewModel playerViewModel, IPlayerSettings hubSettings, PlayerMenus playerMenus, Action<ElementTheme> onThemeChanged)
    {
        this.playerViewModel = playerViewModel;
        viewModel = playerViewModel;
        this.hubSettings = hubSettings;
        this.onThemeChanged = onThemeChanged;
        InitializeComponent();

        hubMediaBar = new HubMediaBar(playerViewModel, hubSettings, playerMenus);
        hubMediaBar.NowPlayingRequested += (_, _) => NowPlayingRequested?.Invoke(this, EventArgs.Empty);
        hubMediaBar.PlayerActionRequested += (_, action) => PlayerActionRequested?.Invoke(this, action);
        HubMediaBarHost.Content = hubMediaBar;
        playerViewModel.PropertyChanged += OnPlayerViewModelChanged;

        userTheme = hubSettings.Theme;
        RootGrid.RequestedTheme = userTheme;
        hubSettings.AppThemeChanged += OnAppThemeChanged;
        hubSettings.AdaptiveAppThemeChanged += OnAdaptiveAppThemeSettingChanged;
        hubSettings.WindowGlazeChanged += OnGlazeSettingsChanged;
        layout = HubSidebarStore.LoadLayout();
        paneWidth = Math.Clamp(HubSidebarStore.LoadPaneWidth(DefaultPaneWidth), MinPaneWidth, MaxPaneWidth);
        HubNav.OpenPaneLength = paneWidth;
        HubNav.DisplayModeChanged += OnDisplayModeChanged;
        ApplyDisplayMode(HubNav.DisplayMode);
        PositionPaneSplitter();
        HubSidebarStore.LayoutChanged += OnSidebarLayoutChanged;
        SongRowControl.ArtistRequested += OnSongRowArtistRequested;
        SongRowControl.AlbumRequested += OnSongRowAlbumRequested;
        RebuildSidebar();
        playerViewModel.PropertyChanged += OnViewModelPropertyChanged;
        HubTitle.Text = HubNav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault()?.Content?.ToString() ?? string.Empty;
        ShowHome();
        playerViewModel.Run(playerViewModel.EnsureLibraryIndexAsync);
    }

    // Raised when the user asks for now playing. The shell shows its player in place of the hub.
    internal event EventHandler? NowPlayingRequested;

    // Raised when a transport action needs the full player's sidebar or options. The shell opens now playing to show it.
    internal event EventHandler<HubPlayerAction>? PlayerActionRequested;

    // Unhooks the hub from the shared view model while the shell shows now playing, so it stops reacting to playback.
    internal void Suspend()
    {
        playerViewModel.PropertyChanged -= OnPlayerViewModelChanged;
        playerViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        hubSettings.AppThemeChanged -= OnAppThemeChanged;
        hubSettings.AdaptiveAppThemeChanged -= OnAdaptiveAppThemeSettingChanged;
        hubSettings.WindowGlazeChanged -= OnGlazeSettingsChanged;
        HubSidebarStore.LayoutChanged -= OnSidebarLayoutChanged;
        hubMediaBar.Suspend();
        HubMediaBarHost.Visibility = Visibility.Collapsed;
    }

    // Rehooks the hub to the shared view model when the shell returns to it.
    internal void Resume()
    {
        playerViewModel.PropertyChanged += OnPlayerViewModelChanged;
        playerViewModel.PropertyChanged += OnViewModelPropertyChanged;
        hubSettings.AppThemeChanged += OnAppThemeChanged;
        hubSettings.AdaptiveAppThemeChanged += OnAdaptiveAppThemeSettingChanged;
        hubSettings.WindowGlazeChanged += OnGlazeSettingsChanged;
        HubSidebarStore.LayoutChanged += OnSidebarLayoutChanged;
        hubMediaBar.Resume();
        SetMediaBarVisible(playerViewModel.HasMedia);
    }

    // Unsubscribes from shared services and events. Called by the shell when it closes.
    internal void Shutdown()
    {
        hubMediaBar.Suspend();
        playerViewModel.PropertyChanged -= OnPlayerViewModelChanged;
        playerViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        hubSettings.AppThemeChanged -= OnAppThemeChanged;
        hubSettings.AdaptiveAppThemeChanged -= OnAdaptiveAppThemeSettingChanged;
        hubSettings.WindowGlazeChanged -= OnGlazeSettingsChanged;
        HubSidebarStore.LayoutChanged -= OnSidebarLayoutChanged;
        SongRowControl.ArtistRequested -= OnSongRowArtistRequested;
        SongRowControl.AlbumRequested -= OnSongRowAlbumRequested;
        HubNav.DisplayModeChanged -= OnDisplayModeChanged;
        SavePaneWidth();
    }

    private static string Glyph(string id) => id switch
    {
        "home" => "\uE80F",
        "nowPlaying" => "\uE8D6",
        "network" => "\uE8CE",
        "cd" => "\uF414",
        "devices" => "\uE88E",
        "songs" => "\uEC4F",
        "albums" => "\uED3B",
        "artists" => "\uE716",
        "playlists" => "\uE93F",
        "genres" => "\uE8F1",
        "videos" => "\uE8B2",
        _ => "\uE8B7",
    };

    // Media Player Fluent Icons hold these glyphs, so they need that icon font.
    private static bool UsesMediaPlayerIcons(string id) => id is "cd" or "albums" or "playlists";

    private static string SectionTitleKey(string sectionId) => sectionId switch
    {
        SidebarLayout.SectionMusic => "ContentHub_Music",
        SidebarLayout.SectionVideos => "ContentHub_Videos",
        _ => string.Empty,
    };

    private static string ItemTitle(string id) => Strings.Get(ItemKey(id) + ".Content");

    private static string ItemKey(string id) => id switch
    {
        "videos" => "ContentHub_AllVideos",
        "cd" => "ContentHub_AudioCd",
        _ => "ContentHub_" + char.ToUpperInvariant(id[0]) + id[1..],
    };

    private void OnSidebarLayoutChanged() => RebuildSidebar();

    private void OnAppThemeChanged(ElementTheme theme)
    {
        userTheme = theme;
        if (!hubSettings.AdaptiveAppTheme || !adaptiveThemeRequested) RootGrid.RequestedTheme = theme;
    }

    // The artist or album page asks for a theme matching its artwork. It is only applied when adaptive theme is on.
    private void OnAdaptiveAppThemeRequested(ElementTheme theme)
    {
        adaptiveThemeRequested = true;
        requestedArtworkTheme = theme;
        if (hubSettings.AdaptiveAppTheme) RootGrid.RequestedTheme = theme;
    }

    private void ClearAdaptiveTheme()
    {
        adaptiveThemeRequested = false;
        RootGrid.RequestedTheme = userTheme;
    }

    private void OnAdaptiveAppThemeSettingChanged(bool enabled)
    {
        RootGrid.RequestedTheme = enabled && adaptiveThemeRequested ? requestedArtworkTheme : userTheme;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IContentHubHost.HasAudioCd))
            DispatcherQueue.TryEnqueue(RebuildSidebar);
    }

    // Set while the menu is rebuilt so the selection change it causes does not reload the current page.
    private bool rebuildingSidebar;

    // Rebuilds the nav menu from the layout, in section order, skipping hidden sections and items.
    private void RebuildSidebar()
    {
        layout = HubSidebarStore.LoadLayout();
        var selected = HubNav.SelectedItem as NavigationViewItem;
        var selectedTag = selected?.Tag as string;
        var onFooter = selected != null && HubNav.FooterMenuItems.Contains(selected);

        rebuildingSidebar = true;
        try
        {
            BuildSidebarItems();
            if (onFooter) return;
            var kept = HubNav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(n => (string?)n.Tag == selectedTag);
            if (kept != null)
            {
                HubNav.SelectedItem = kept;
                return;
            }
        }
        finally
        {
            rebuildingSidebar = false;
        }

        // The selected item was hidden, so move to the first visible item and show its page.
        var fallback = HubNav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault();
        if (fallback != null) HubNav.SelectedItem = fallback;
    }

    private void BuildSidebarItems()
    {
        HubNav.MenuItems.Clear();

        var first = true;
        foreach (var section in layout)
        {
            if (!section.Visible) continue;
            var visibleItems = section.Items.Where(i => i.Visible && (i.Id != "cd" || viewModel.HasAudioCd)).ToList();
            if (visibleItems.Count == 0) continue;

            if (section.Id == SidebarLayout.SectionGeneral)
            {
                foreach (var item in visibleItems)
                    HubNav.MenuItems.Add(CreateItem(section.Id, item.Id));
                HubNav.MenuItems.Add(CreateNowPlayingItem());
                first = false;
                continue;
            }

            if (!first) HubNav.MenuItems.Add(new NavigationViewItemSeparator());
            first = false;
            if (section.ShowHeader)
                HubNav.MenuItems.Add(new NavigationViewItemHeader { Content = Strings.Get(SectionTitleKey(section.Id) + ".Content") });
            foreach (var item in visibleItems)
                HubNav.MenuItems.Add(CreateItem(section.Id, item.Id));
        }
    }

    // Now playing is a fixed entry rather than a layout item, so it has no move or hide menu.
    private const string NowPlayingTag = "nowPlaying";

    private NavigationViewItem CreateNowPlayingItem() => new()
    {
        Content = Strings.Get("ContentHub_NowPlaying.Content"),
        Tag = NowPlayingTag,
        Icon = new FontIcon { Glyph = Glyph(NowPlayingTag) },
    };

    private NavigationViewItem CreateItem(string sectionId, string itemId)
    {
        var item = new NavigationViewItem
        {
            Content = ItemTitle(itemId),
            Tag = itemId,
            Icon = UsesMediaPlayerIcons(itemId)
                ? new FontIcon { Glyph = Glyph(itemId), FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["MediaPlayerIcons"] }
                : new FontIcon { Glyph = Glyph(itemId) },
            ContextFlyout = BuildItemMenu(sectionId, itemId),
            AllowDrop = true,
        };
        item.PointerPressed += (_, e) => BeginPointerDrag(item, e, sectionId, itemId);
        item.PointerEntered += (_, _) => OnPointerDragEntered(itemId);
        item.PointerExited += (_, _) => OnPointerDragExited(itemId);
        item.PointerReleased += (_, _) => OnPointerDragReleased(itemId);
        item.PointerCanceled += (_, _) => pointerDrag = null;
        return item;
    }

    private sealed class PointerDrag
    {
        public PointerDrag(string sectionId, string itemId)
        {
            SectionId = sectionId;
            ItemId = itemId;
        }

        public string SectionId { get; }
        public string ItemId { get; }
        public string? TargetId { get; set; }
    }

    private PointerDrag? pointerDrag;

    private void BeginPointerDrag(NavigationViewItem item, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e, string sectionId, string itemId)
    {
        if (!e.GetCurrentPoint(item).Properties.IsLeftButtonPressed) return;
        pointerDrag = new PointerDrag(sectionId, itemId);
    }

    // The pointer entering another item during a drag makes that item the drop target.
    private void OnPointerDragEntered(string itemId)
    {
        if (pointerDrag is null || pointerDrag.ItemId == itemId) return;
        pointerDrag.TargetId = itemId;
    }

    private void OnPointerDragExited(string itemId)
    {
        if (pointerDrag?.TargetId == itemId) pointerDrag.TargetId = null;
    }

    // Releasing over an item drops the dragged item at that item's position. The layout changes only here, never mid-drag.
    private void OnPointerDragReleased(string itemId)
    {
        var drag = pointerDrag;
        pointerDrag = null;
        if (drag is null || drag.ItemId == itemId) return;
        MoveToTarget(drag.SectionId, drag.ItemId, itemId);
    }

    private void MoveToTarget(string sourceSection, string sourceId, string targetId)
    {
        if (SidebarLayoutEditor.MoveToTarget(layout, sourceSection, sourceId, targetId)) CommitLayout();
    }

    private MenuFlyout BuildItemMenu(string sectionId, string itemId)
    {
        var section = layout.First(s => s.Id == sectionId);
        var index = section.Items.FindIndex(i => i.Id == itemId);
        var last = section.Items.Count - 1;

        var flyout = new MenuFlyout();
        flyout.Items.Add(MenuItem(Strings.Get("SidebarMenu_MoveTop.Text"), "\uE898", index > 0, () => MoveItem(sectionId, itemId, SidebarMoveKind.Top)));
        flyout.Items.Add(MenuItem(Strings.Get("SidebarMenu_MoveUp.Text"), "\uE70E", index > 0, () => MoveItem(sectionId, itemId, SidebarMoveKind.Up)));
        flyout.Items.Add(MenuItem(Strings.Get("SidebarMenu_MoveDown.Text"), "\uE70D", index < last, () => MoveItem(sectionId, itemId, SidebarMoveKind.Down)));
        flyout.Items.Add(MenuItem(Strings.Get("SidebarMenu_MoveBottom.Text"), "\uE896", index < last, () => MoveItem(sectionId, itemId, SidebarMoveKind.Bottom)));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(MenuItem(Strings.Get("SidebarMenu_Unpin.Text"), "\uE77A", true, () => HideItem(sectionId, itemId)));
        flyout.Items.Add(MenuItem(Strings.Get("SidebarMenu_RemoveSection.Text"), "\uF166", true, () => HideSection(sectionId)));
        return flyout;
    }

    private static MenuFlyoutItem MenuItem(string text, string glyph, bool enabled, Action onClick)
    {
        var mi = new MenuFlyoutItem
        {
            Text = text,
            Icon = new FontIcon { Glyph = glyph },
            IsEnabled = enabled,
        };
        mi.Click += (_, _) => onClick();
        return mi;
    }

    private void MoveItem(string sectionId, string itemId, SidebarMoveKind kind)
    {
        if (SidebarLayoutEditor.Move(layout, sectionId, itemId, kind)) CommitLayout();
    }

    private void HideItem(string sectionId, string itemId)
    {
        SidebarLayoutEditor.HideItem(layout, sectionId, itemId);
        CommitLayout();
    }

    private void HideSection(string sectionId)
    {
        SidebarLayoutEditor.HideSection(layout, sectionId);
        CommitLayout();
    }

    // Saving raises SidebarLayoutChanged, which rebuilds the menu.
    private void CommitLayout() => HubSidebarStore.SaveLayout(layout);


    private void OnPaneSplitterManipulationStarted(object sender, Microsoft.UI.Xaml.Input.ManipulationStartedRoutedEventArgs e)
    {
        dragStartWidth = HubNav.OpenPaneLength;
    }

    private void OnPaneSplitterManipulationDelta(object sender, Microsoft.UI.Xaml.Input.ManipulationDeltaRoutedEventArgs e)
    {
        paneWidth = Math.Clamp(dragStartWidth + e.Cumulative.Translation.X, MinPaneWidth, MaxPaneWidth);
        HubNav.OpenPaneLength = paneWidth;
        PositionPaneSplitter();
    }

    // Keeps the splitter grip on the pane's right edge.
    private void PositionPaneSplitter()
    {
        PaneSplitter.Margin = new Thickness(paneWidth - PaneSplitter.Width / 2, 0, 0, 0);
    }

    private void SavePaneWidth() => HubSidebarStore.SavePaneWidth(paneWidth);

    private void OnDisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args) => ApplyDisplayMode(args.DisplayMode);

    // The resize handle only makes sense while the pane is expanded beside the content.
    private void ApplyDisplayMode(NavigationViewDisplayMode mode)
    {
        var expanded = mode == NavigationViewDisplayMode.Expanded;
        PaneSplitter.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        // Minimal padding applies only when neither the expanded nor the compact pane is shown.
        var minimal = mode == NavigationViewDisplayMode.Minimal;
        AnimatePadding((Thickness)RootGrid.Resources[minimal ? "HubContentMinimalPadding" : "HubContentPadding"]);
    }

    // WinUI has no thickness animation, so padding is interpolated on each rendered frame.
    private void AnimatePadding(Thickness target)
    {
        paddingFrom = HubContentHost.Padding;
        paddingTo = target;
        paddingStarted = DateTime.UtcNow;
        CompositionTarget.Rendering -= OnPaddingFrame;
        if (paddingFrom == paddingTo)
        {
            HubContentHost.Padding = paddingTo;
            return;
        }
        CompositionTarget.Rendering += OnPaddingFrame;
    }

    private void OnPaddingFrame(object? sender, object e)
    {
        var progress = Math.Min((DateTime.UtcNow - paddingStarted).TotalMilliseconds / PaddingAnimationMilliseconds, 1);
        var eased = 1 - Math.Pow(1 - progress, 3);
        HubContentHost.Padding = new Thickness(
            Lerp(paddingFrom.Left, paddingTo.Left, eased),
            Lerp(paddingFrom.Top, paddingTo.Top, eased),
            Lerp(paddingFrom.Right, paddingTo.Right, eased),
            Lerp(paddingFrom.Bottom, paddingTo.Bottom, eased));
        if (progress >= 1) CompositionTarget.Rendering -= OnPaddingFrame;
    }

    private static double Lerp(double from, double to, double t) => from + (to - from) * t;

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (rebuildingSidebar) return;
        if (args.SelectedItemContainer is not NavigationViewItem { Tag: string tag } item) return;

        HubTitle.Text = item.Content?.ToString() ?? string.Empty;
        hubBackStack.Clear();

        switch (tag)
        {
            case "home":
                ShowHome();
                break;
            case NowPlayingTag:
                NowPlayingRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "settings":
                ShowSettings();
                break;
            case "songs":
                ShowHubPage(ref hubSongsPage, CreateSongsPage);
                break;
            case "albums":
                ShowHubPage(ref hubAlbumsPage, CreateAlbumsPage);
                break;
            case "artists":
                ShowHubPage(ref hubArtistsPage, CreateArtistsPage);
                break;
            case "genres":
                ShowHubPage(ref hubGenresPage, () => new HubGenresPage(viewModel));
                break;
            case "videos":
                ShowHubPage(ref hubVideosPage, () => new HubVideosPage(viewModel, hubSettings));
                break;
            case "playlists":
                ShowHubPage(ref hubPlaylistsPage, CreatePlaylistsPage);
                break;
            case "devices":
            case "network":
                ShowComingSoon();
                break;
            case "cd":
                viewModel.OpenAudioCdCommand.Execute(null);
                break;
        }
    }

    private void OnNavItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is not NavigationViewItem { Tag: string tag }) return;

        switch (tag)
        {
            case "open":
                viewModel.OpenFilesCommand.Execute(null);
                break;
            case "addFolders":
                ShowSettings();
                settingsView?.ShowLibraryLocations();
                break;
        }
    }

    private void OnBackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args)
    {
        if (hubBackStack.Count > 0)
        {
            ShowHubContent(hubBackStack.Pop(), pushCurrent: false, forward: false);
            return;
        }
        HubNav.IsBackEnabled = false;

        var home = HubNav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(n => (string?)n.Tag == "home");
        if (home != null && !ReferenceEquals(HubNav.SelectedItem, home))
            HubNav.SelectedItem = home;
        else
            ShowHome();
    }

    private void ShowHome()
    {
        hubBackStack.Clear();
        ClearArtistTint();
        ClearAdaptiveTheme();
        HubNav.IsBackEnabled = false;
        hubHomePage ??= new HubHomePage(viewModel, hubSettings);
        hubHomePage.Refresh();
        HomeHost.Content = hubHomePage;
        ComingSoonContent.Visibility = Visibility.Collapsed;
        ShowChrome(homeVisible: true);
    }

    // The bottom bar only appears while media is loaded, so an idle hub keeps its full content area.
    private void OnPlayerViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PlayerViewModel.HasMedia)) return;
        DispatcherQueue.TryEnqueue(() => SetMediaBarVisible(playerViewModel.HasMedia));
    }

    // Shows the mini bar with its slide-in, or slides it out and collapses it when nothing is playing.
    private void SetMediaBarVisible(bool visible)
    {
        if (visible)
        {
            HubMediaBarHost.Visibility = Visibility.Visible;
            hubMediaBar.PlayEnterAnimation();
            return;
        }
        hubMediaBar.PlayExitAnimation(() => HubMediaBarHost.Visibility = Visibility.Collapsed);
    }

    private void ShowSettings()
    {
        settingsView ??= new SettingsView(playerViewModel, onThemeChanged, compactSidebar: false);
        HubFrame.Content = settingsView;
        HomeContent.Visibility = Visibility.Collapsed;
        HubFrame.Visibility = Visibility.Visible;
        HubTitle.Visibility = Visibility.Collapsed;
    }

    private HubArtistsPage CreateArtistsPage()
    {
        var page = new HubArtistsPage(viewModel, hubSettings);
        page.ArtistOpened += (_, entry) => OpenArtistPage(entry.Title);
        page.ArtistInfoRequested += (_, name) => OpenArtistPage(name, scrollToInfo: true);
        return page;
    }

    private void OpenArtistPage(string artistName, bool scrollToInfo = false)
    {
        var details = new HubArtistDetailsPage(viewModel, hubSettings, artistName, viewModel.LibraryIndexer.Items);
        details.ArtistOpened += (_, name) => OpenArtistPage(name);
        details.AlbumOpened += (_, album) => OpenAlbumPage(album);
        details.AlbumNameOpened += (_, album) => OpenAlbumByName(album);
        details.TintRequested += (_, color) => SetArtistTint(color);
        details.AppThemeRequested += (_, theme) => OnAdaptiveAppThemeRequested(theme);
        if (scrollToInfo) details.ScrollToArtistInfoOnLoad();
        ShowHubContent(details, pushCurrent: true);
    }

    private HubSongsPage CreateSongsPage()
    {
        var page = new HubSongsPage(viewModel);
        page.AlbumNameOpened += (_, album) => OpenAlbumByName(album);
        page.ArtistNameOpened += (_, name) => OpenArtistPage(name);
        return page;
    }

    private HubPlaylistsPage CreatePlaylistsPage()
    {
        var page = new HubPlaylistsPage(viewModel);
        page.PlaylistOpened += (_, playlist) => OpenPlaylistPage(playlist);
        return page;
    }

    private void OpenPlaylistPage(SavedPlaylist playlist)
    {
        var details = new HubPlaylistDetailsPage(viewModel, hubSettings, playlist);
        ShowHubContent(details, pushCurrent: true);
    }

    private HubAlbumsPage CreateAlbumsPage()
    {
        var page = new HubAlbumsPage(viewModel, hubSettings);
        page.AlbumOpened += (_, album) => OpenAlbumPage(album);
        page.ArtistNameOpened += (_, name) => OpenArtistPage(name);
        return page;
    }

    private void OpenAlbumPage(LibraryHubEntry album)
    {
        var details = new AlbumDetailsPage(viewModel, hubSettings, album, viewModel.LibraryIndexer.Items);
        details.ArtistOpened += (_, name) => OpenArtistPage(name);
        details.TintRequested += (_, color) => SetArtistTint(color);
        details.AppThemeRequested += (_, theme) => OnAdaptiveAppThemeRequested(theme);
        ShowHubContent(details, pushCurrent: true);
    }

    // A song row's artist link opens that artist. The album link needs the album entry, so it is looked up from the library.
    private void OnSongRowArtistRequested(object? sender, LibraryHubEntry song) => OpenArtistPage(song.Artist);

    private void OnSongRowAlbumRequested(object? sender, LibraryHubEntry song)
    {
        var album = LibraryHubEntries.FindAlbumContaining(Albums(), song);
        if (album is not null) OpenAlbumPage(album);
    }

    // The song menu's Show album item only carries the album name.
    private void OpenAlbumByName(string albumName)
    {
        var album = LibraryHubEntries.FindAlbumByTitle(Albums(), albumName);
        if (album is not null) OpenAlbumPage(album);
    }

    // Album entries are built from the library index once per lookup, not once per callback.
    private IReadOnlyList<LibraryHubEntry> Albums() =>
        LibraryHubEntries.Build(LibraryHubKind.Albums, viewModel.LibraryIndexer.Items, LibraryHiddenStore.Paths);

    private void ShowHubPage<T>(ref T? page, Func<T> create) where T : UserControl
    {
        page ??= create();
        ShowHubContent(page);
    }

    private void OnHubSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        EnsureHubSearchPage().UpdateQuery(sender.Text);
    }

    private void OnHubSearchSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is LibrarySearchSuggestion suggestion) ShowSearch(suggestion.Text);
    }

    private void OnHubSearchQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => ShowSearch(args.QueryText);

    // Opens the search page for the query. An empty query leaves the current page as it is.
    private void ShowSearch(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return;
        var page = EnsureHubSearchPage();
        page.Search(query.Trim());
        HubTitle.Text = Strings.Get("Search_Title");
        ShowHubContent(page, pushCurrent: true);
    }

    private HubSearchPage EnsureHubSearchPage()
    {
        if (hubSearchPage is not null) return hubSearchPage;
        hubSearchPage = new HubSearchPage(viewModel, hubSettings);
        HubSearchBox.DisplayMemberPath = nameof(LibrarySearchSuggestion.Text);
        HubSearchBox.TextMemberPath = nameof(LibrarySearchSuggestion.Text);
        hubSearchPage.SuggestionsChanged += (_, suggestions) => HubSearchBox.ItemsSource = suggestions;
        return hubSearchPage;
    }

    private void ShowHubContent(UserControl content, bool pushCurrent = false, bool forward = true)
    {
        if (pushCurrent && HubFrame.Content is UserControl current && !ReferenceEquals(current, content))
            hubBackStack.Push(current);
        HubFrame.Content = content;
        if (content is not HubArtistDetailsPage) ClearArtistTint();
        if (content is not (HubArtistDetailsPage or AlbumDetailsPage)) ClearAdaptiveTheme();
        HubNav.IsBackEnabled = hubBackStack.Count > 0;
        ShowChrome(homeVisible: false, showHubTitle: content is not (HubArtistDetailsPage or AlbumDetailsPage or HubPlaylistDetailsPage));
        PlayPageTransition(content, forward);
    }

    // Switches between the home/coming-soon area and the hub frame. Detail pages have their own large title, so the hub title is hidden for them.
    private void ShowChrome(bool homeVisible, bool showHubTitle = true)
    {
        HomeContent.Visibility = homeVisible ? Visibility.Visible : Visibility.Collapsed;
        HubFrame.Visibility = homeVisible ? Visibility.Collapsed : Visibility.Visible;
        HubTitle.Visibility = showHubTitle ? Visibility.Visible : Visibility.Collapsed;
    }

    // Slides the incoming page in from the side it is navigating toward, with a fade.
    private void PlayPageTransition(UserControl content, bool forward)
    {
        var offset = forward ? 48d : -48d;
        content.Opacity = 0;
        var transform = new Microsoft.UI.Xaml.Media.TranslateTransform { X = offset };
        content.RenderTransform = transform;

        var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        storyboard.Children.Add(Animate(content, "Opacity", 0, 1));
        storyboard.Children.Add(Animate(transform, "X", offset, 0));
        storyboard.Begin();
    }

    private static Microsoft.UI.Xaml.Media.Animation.DoubleAnimation Animate(DependencyObject target, string property, double from, double to)
    {
        var animation = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(260)),
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut },
        };
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(animation, target);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(animation, property);
        return animation;
    }

    private void ShowComingSoon()
    {
        hubBackStack.Clear();
        ClearArtistTint();
        ClearAdaptiveTheme();
        HubNav.IsBackEnabled = false;
        HomeHost.Content = null;
        ComingSoonContent.Visibility = Visibility.Visible;
        ShowChrome(homeVisible: true);
    }

    // Fades the artist colour in behind the navigation view at the window glaze opacity.
    private void SetArtistTint(Windows.UI.Color color)
    {
        ArtistTintLayer.Fill = new SolidColorBrush(color);
        FadeArtistTint(to: GlazeTargetOpacity());
    }

    // Fades the tint back out so the window returns to its normal material.
    private void ClearArtistTint() => FadeArtistTint(to: 0);

    private double GlazeTargetOpacity() =>
        hubSettings.WindowGlazeEnabled ? hubSettings.WindowGlazeOpacity / 100.0 : 0;

    private void FadeArtistTint(double to)
    {
        var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        storyboard.Children.Add(Animate(ArtistTintLayer, "Opacity", ArtistTintLayer.Opacity, to));
        storyboard.Begin();
    }

    // Re-applies the glaze when the user changes its toggle or intensity while a page is open.
    private void OnGlazeSettingsChanged()
    {
        if (ArtistTintLayer.Opacity > 0)
            FadeArtistTint(to: GlazeTargetOpacity());
    }
}
