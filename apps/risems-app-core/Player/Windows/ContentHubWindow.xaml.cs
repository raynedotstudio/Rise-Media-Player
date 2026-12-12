using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Rise.App.Player.Services;
using Rise.App.Player.ViewModels;

namespace Rise.App.Player;

public sealed partial class ContentHubWindow : Window
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private const int BaseWidth = 1000;
    private const int BaseHeight = 680;

    private const double MinPaneWidth = 160;
    private const double MaxPaneWidth = 420;
    private const double DefaultPaneWidth = 320;

    private readonly PlayerViewModel viewModel;
    private readonly Action<ElementTheme> onThemeChanged;
    private SettingsView? settingsView;
    private LibraryDebugPage? libraryDebugPage;
    private HubSongsPage? hubSongsPage;
    private HubAlbumsPage? hubAlbumsPage;
    private HubHomePage? hubHomePage;
    private HubArtistsPage? hubArtistsPage;
    private ElementTheme userTheme = ElementTheme.Default;
    private ElementTheme requestedArtworkTheme = ElementTheme.Default;
    private bool adaptiveThemeRequested;
    private readonly Stack<UserControl> hubBackStack = new();
    private HubGenresPage? hubGenresPage;
    private HubVideosPage? hubVideosPage;
    private List<SidebarSection> layout = new();
    private double paneWidth = DefaultPaneWidth;
    private double dragStartWidth = DefaultPaneWidth;

    public ContentHubWindow(PlayerViewModel viewModel, Action<ElementTheme> onThemeChanged)
    {
        this.viewModel = viewModel;
        this.onThemeChanged = onThemeChanged;
        InitializeComponent();

        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Title = Strings.Get("ContentHubWindow.Title");
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        SetTitleBar(HubTitleBar);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "App", "App.ico");
        if (File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);

        var dpi = GetDpiForWindow(handle);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(
            (int)Math.Round(BaseWidth * scale),
            (int)Math.Round(BaseHeight * scale)));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)Math.Round(640 * scale);
            presenter.PreferredMinimumHeight = (int)Math.Round(440 * scale);
        }

        userTheme = PlayerSettings.LoadTheme();
        RootGrid.RequestedTheme = userTheme;
        PlayerSettings.AppThemeChanged += OnAppThemeChanged;
        Closed += (_, _) => PlayerSettings.AppThemeChanged -= OnAppThemeChanged;
        PlayerSettings.AdaptiveAppThemeChanged += OnAdaptiveAppThemeSettingChanged;
        Closed += (_, _) => PlayerSettings.AdaptiveAppThemeChanged -= OnAdaptiveAppThemeSettingChanged;
        ApplyHubMaterial(PlayerSettings.LoadHubMaterial());
        PlayerSettings.HubMaterialChanged += OnHubMaterialChanged;
        Closed += (_, _) => PlayerSettings.HubMaterialChanged -= OnHubMaterialChanged;
        PlayerSettings.WindowGlazeChanged += OnGlazeSettingsChanged;
        Closed += (_, _) => PlayerSettings.WindowGlazeChanged -= OnGlazeSettingsChanged;
        layout = PlayerSettings.LoadSidebarLayout();
        paneWidth = Math.Clamp(PlayerSettings.LoadContentHubSidebarWidth(DefaultPaneWidth), MinPaneWidth, MaxPaneWidth);
        HubNav.OpenPaneLength = paneWidth;
        HubNav.DisplayModeChanged += (_, args) => ApplyDisplayMode(args.DisplayMode);
        PositionPaneSplitter();
        LibraryContextMenu.ActiveHubWindowHandle = handle;
        Closed += (_, _) => LibraryContextMenu.ActiveHubWindowHandle = IntPtr.Zero;
        Closed += (_, _) => SavePaneWidth();
        PlayerSettings.SidebarLayoutChanged += OnSidebarLayoutChanged;
        Closed += (_, _) => PlayerSettings.SidebarLayoutChanged -= OnSidebarLayoutChanged;
        SongRowControl.ArtistRequested += OnSongRowArtistRequested;
        SongRowControl.AlbumRequested += OnSongRowAlbumRequested;
        Closed += (_, _) =>
        {
            SongRowControl.ArtistRequested -= OnSongRowArtistRequested;
            SongRowControl.AlbumRequested -= OnSongRowAlbumRequested;
        };
        RebuildSidebar();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Closed += (_, _) => viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        HubTitle.Text = HubNav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault()?.Content?.ToString() ?? string.Empty;
        ShowHome();
        _ = viewModel.EnsureLibraryIndexAsync();
    }

    private static string Glyph(string id) => id switch
    {
        "home" => "\uE80F",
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
        if (!PlayerSettings.LoadAdaptiveAppTheme() || !adaptiveThemeRequested) RootGrid.RequestedTheme = theme;
    }

    // The artist or album page asks for a theme matching its artwork. It is only applied when adaptive theme is on.
    private void OnAdaptiveAppThemeRequested(ElementTheme theme)
    {
        adaptiveThemeRequested = true;
        requestedArtworkTheme = theme;
        if (PlayerSettings.LoadAdaptiveAppTheme()) RootGrid.RequestedTheme = theme;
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
        if (e.PropertyName == nameof(PlayerViewModel.HasAudioCd))
            DispatcherQueue.TryEnqueue(RebuildSidebar);
    }

    // Set while the menu is rebuilt so the selection change it causes does not reload the current page.
    private bool rebuildingSidebar;

    // Rebuilds the nav menu from the layout, in section order, skipping hidden sections and items.
    private void RebuildSidebar()
    {
        layout = PlayerSettings.LoadSidebarLayout();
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

    // Moves the dragged item to the target's position in its section, which may be in another section.
    private void MoveToTarget(string sourceSection, string sourceId, string targetId)
    {
        var targetSection = layout.FirstOrDefault(s => s.Items.Any(i => i.Id == targetId))?.Id;
        if (targetSection is null) return;

        var source = layout.First(s => s.Id == sourceSection);
        var dest = layout.First(s => s.Id == targetSection);
        var entry = source.Items.FirstOrDefault(i => i.Id == sourceId);
        if (entry is null) return;
        source.Items.Remove(entry);
        var index = dest.Items.FindIndex(i => i.Id == targetId);
        dest.Items.Insert(index < 0 ? dest.Items.Count : index, entry);
        CommitLayout();
    }

    private MenuFlyout BuildItemMenu(string sectionId, string itemId)
    {
        var section = layout.First(s => s.Id == sectionId);
        var index = section.Items.FindIndex(i => i.Id == itemId);
        var last = section.Items.Count - 1;

        var flyout = new MenuFlyout();
        flyout.Items.Add(MenuItem(Strings.Get("SidebarMenu_MoveTop.Text"), "\uE898", index > 0, () => MoveItem(sectionId, itemId, MoveKind.Top)));
        flyout.Items.Add(MenuItem(Strings.Get("SidebarMenu_MoveUp.Text"), "\uE70E", index > 0, () => MoveItem(sectionId, itemId, MoveKind.Up)));
        flyout.Items.Add(MenuItem(Strings.Get("SidebarMenu_MoveDown.Text"), "\uE70D", index < last, () => MoveItem(sectionId, itemId, MoveKind.Down)));
        flyout.Items.Add(MenuItem(Strings.Get("SidebarMenu_MoveBottom.Text"), "\uE896", index < last, () => MoveItem(sectionId, itemId, MoveKind.Bottom)));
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

    private enum MoveKind { Top, Up, Down, Bottom }

    private void MoveItem(string sectionId, string itemId, MoveKind kind)
    {
        var section = layout.First(s => s.Id == sectionId);
        var index = section.Items.FindIndex(i => i.Id == itemId);
        if (index < 0) return;
        var entry = section.Items[index];
        section.Items.RemoveAt(index);
        var target = kind switch
        {
            MoveKind.Top => 0,
            MoveKind.Up => Math.Max(0, index - 1),
            MoveKind.Down => Math.Min(section.Items.Count, index + 1),
            _ => section.Items.Count,
        };
        section.Items.Insert(target, entry);
        CommitLayout();
    }

    private void HideItem(string sectionId, string itemId)
    {
        var section = layout.First(s => s.Id == sectionId);
        var entry = section.Items.First(i => i.Id == itemId);
        entry.Visible = false;
        CommitLayout();
    }

    private void HideSection(string sectionId)
    {
        layout.First(s => s.Id == sectionId).Visible = false;
        CommitLayout();
    }

    // Saving raises SidebarLayoutChanged, which rebuilds the menu.
    private void CommitLayout() => PlayerSettings.SaveSidebarLayout(layout);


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

    private void SavePaneWidth() => PlayerSettings.SaveContentHubSidebarWidth(paneWidth);

    // The resize handle only makes sense while the pane is expanded beside the content.
    private void ApplyDisplayMode(NavigationViewDisplayMode mode)
    {
        var expanded = mode == NavigationViewDisplayMode.Expanded;
        PaneSplitter.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
    }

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
            case "settings":
                ShowSettings();
                break;
            case "libraryDebug":
                ShowLibraryDebug();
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
                ShowHubPage(ref hubVideosPage, () => new HubVideosPage(viewModel));
                break;
            case "playlists":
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
                viewModel.OpenFolderCommand.Execute(null);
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
        hubHomePage ??= CreateHomePage();
        hubHomePage.Refresh();
        HomeHost.Content = hubHomePage;
        ComingSoonContent.Visibility = Visibility.Collapsed;
        HomeContent.Visibility = Visibility.Visible;
        HubFrame.Visibility = Visibility.Collapsed;
        HubTitle.Visibility = Visibility.Visible;
    }

    private void ShowSettings()
    {
        settingsView ??= new SettingsView(viewModel, onThemeChanged, compactSidebar: false);
        HubFrame.Content = settingsView;
        HomeContent.Visibility = Visibility.Collapsed;
        HubFrame.Visibility = Visibility.Visible;
        HubTitle.Visibility = Visibility.Collapsed;
    }

    private void ShowLibraryDebug()
    {
        libraryDebugPage ??= new LibraryDebugPage(viewModel);
        ShowHubContent(libraryDebugPage);
    }

    private HubArtistsPage CreateArtistsPage()
    {
        var page = new HubArtistsPage(viewModel);
        page.ArtistOpened += (_, entry) => OpenArtistPage(entry.Title);
        page.ArtistNameOpened += (_, name) => OpenArtistPage(name);
        page.ArtistInfoRequested += (_, name) => OpenArtistPage(name, scrollToInfo: true);
        return page;
    }

    private void OpenArtistPage(string artistName, bool scrollToInfo = false)
    {
        var details = new HubArtistDetailsPage(viewModel, artistName, viewModel.LibraryIndexer.Items);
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

    private HubHomePage CreateHomePage()
    {
        return new HubHomePage(viewModel);
    }

    private HubAlbumsPage CreateAlbumsPage()
    {
        var page = new HubAlbumsPage(viewModel);
        page.AlbumOpened += (_, album) => OpenAlbumPage(album);
        page.ArtistNameOpened += (_, name) => OpenArtistPage(name);
        return page;
    }

    private void OpenAlbumPage(LibraryHubEntry album)
    {
        var details = new AlbumDetailsPage(viewModel, album, viewModel.LibraryIndexer.Items);
        details.ArtistOpened += (_, name) => OpenArtistPage(name);
        details.TintRequested += (_, color) => SetArtistTint(color);
        details.AppThemeRequested += (_, theme) => OnAdaptiveAppThemeRequested(theme);
        ShowHubContent(details, pushCurrent: true);
    }

    // A song row's artist link opens that artist. The album link needs the album entry, so it is looked up from the library.
    private void OnSongRowArtistRequested(object? sender, LibraryHubEntry song) => OpenArtistPage(song.Artist);

    private void OnSongRowAlbumRequested(object? sender, LibraryHubEntry song)
    {
        var album = LibraryHubEntries.Build(LibraryHubKind.Albums, viewModel.LibraryIndexer.Items)
            .FirstOrDefault(a => a.Paths.Intersect(song.Paths, StringComparer.OrdinalIgnoreCase).Any());
        if (album is not null) OpenAlbumPage(album);
    }

    // Finds the first album with this title, for the song menu's Show album item, which only carries the album name.
    private void OpenAlbumByName(string albumName)
    {
        var album = LibraryHubEntries.Build(LibraryHubKind.Albums, viewModel.LibraryIndexer.Items)
            .FirstOrDefault(a => string.Equals(a.Title, albumName, StringComparison.OrdinalIgnoreCase));
        if (album is not null) OpenAlbumPage(album);
    }

    private void ShowHubPage<T>(ref T? page, Func<T> create) where T : UserControl
    {
        page ??= create();
        ShowHubContent(page);
    }

    private void ShowHubContent(UserControl content, bool pushCurrent = false, bool forward = true)
    {
        if (pushCurrent && HubFrame.Content is UserControl current && !ReferenceEquals(current, content))
            hubBackStack.Push(current);
        HubFrame.Content = content;
        if (content is not HubArtistDetailsPage) ClearArtistTint();
        if (content is not (HubArtistDetailsPage or AlbumDetailsPage)) ClearAdaptiveTheme();
        HubNav.IsBackEnabled = hubBackStack.Count > 0;
        HomeContent.Visibility = Visibility.Collapsed;
        HubFrame.Visibility = Visibility.Visible;
        HubTitle.Visibility = Visibility.Visible;
        PlayPageTransition(content, forward);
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
        HomeContent.Visibility = Visibility.Visible;
        HubFrame.Visibility = Visibility.Collapsed;
        HubTitle.Visibility = Visibility.Visible;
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
        PlayerSettings.LoadWindowGlazeEnabled() ? PlayerSettings.LoadWindowGlazeOpacity() / 100.0 : 0;

    private void FadeArtistTint(double to)
    {
        var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        storyboard.Children.Add(Animate(ArtistTintLayer, "Opacity", ArtistTintLayer.Opacity, to));
        storyboard.Begin();
    }

    // Applies the content hub material chosen in settings.
    private void ApplyHubMaterial(string material)
    {
        SystemBackdrop = material switch
        {
            "Tabbed" => new MicaBackdrop { Kind = MicaKind.BaseAlt },
            "Acrylic" => new DesktopAcrylicBackdrop(),
            _ => new MicaBackdrop { Kind = MicaKind.Base },
        };
    }

    private void OnHubMaterialChanged(string material) => DispatcherQueue.TryEnqueue(() => ApplyHubMaterial(material));

    // Re-applies the glaze when the user changes its toggle or intensity while a page is open.
    private void OnGlazeSettingsChanged()
    {
        if (ArtistTintLayer.Opacity > 0)
            FadeArtistTint(to: GlazeTargetOpacity());
    }
}
